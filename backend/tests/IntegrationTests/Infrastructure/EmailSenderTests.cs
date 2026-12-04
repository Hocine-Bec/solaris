using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Application.Common.Exceptions;
using Application.Common.Models;
using Application.Interfaces.Services;
using FluentAssertions;
using Infrastructure;
using Infrastructure.Measurement;
using Infrastructure.Outbox;
using Domain.Entities;
using Domain.Enums;
using Infrastructure.Services;
using Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using TestUtilities.Base;
using TestUtilities.Factories;
using TestUtilities.Database;

namespace IntegrationTests.Infrastructure;

// The email senders and the measurement harness around them (docs/measurements.md §4), on this test's database.
public class EmailSenderTests(PostgresFixture database) : IntegrationTestBase(database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly EmailMessage Welcome =
        new("LeadWelcome:123", "jane.doe@example.com", "Jane", "Welcome", "<p>Hello</p>", "Hello");

    #region DeliveryLoggingEmailSender

    [Fact]
    public async Task DeliveryLogging_InnerSenderSucceeds_WritesOneRowAfterIt()
    {
        await using var services = BuildServices(harness: false);
        var sender = new DeliveryLoggingEmailSender(new StubSender(), services.GetRequiredService<IServiceScopeFactory>());
        var before = DateTime.UtcNow;

        await sender.SendAsync(Welcome, Ct);

        var row = await Context.EmailDeliveries.AsNoTracking().SingleAsync(Ct);
        row.NotificationKey.Should().Be("LeadWelcome:123");
        row.Recipient.Should().Be("jane.doe@example.com");
        row.Subject.Should().Be("Welcome");
        row.SentAt.Should().BeOnOrAfter(before.AddMilliseconds(-1)).And.BeOnOrBefore(DateTime.UtcNow);
    }

    [Fact]
    public async Task DeliveryLogging_InnerSenderFails_WritesNothingAndRethrows()
    {
        await using var services = BuildServices(harness: false);
        var sender = new DeliveryLoggingEmailSender(new StubSender(fails: true),
            services.GetRequiredService<IServiceScopeFactory>());

        var act = () => sender.SendAsync(Welcome, Ct);

        await act.Should().ThrowAsync<MailServerUnavailableException>();
        (await Context.EmailDeliveries.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task DeliveryLogging_SameNotificationSentTwice_WritesTwoRows()
    {
        // A re-send must show up as a duplicate, so the key is deliberately not unique.
        await using var services = BuildServices(harness: false);
        var sender = new DeliveryLoggingEmailSender(new StubSender(), services.GetRequiredService<IServiceScopeFactory>());

        await sender.SendAsync(Welcome, Ct);
        await sender.SendAsync(Welcome, Ct);

        (await Context.EmailDeliveries.CountAsync(d => d.NotificationKey == "LeadWelcome:123", Ct)).Should().Be(2);
    }

    #endregion

    #region FaultInjectingEmailSender

    [Fact]
    public async Task FaultInjecting_FaultOn_FailsWithoutReachingTheInnerSender()
    {
        var inner = new StubSender();
        var fault = new EmailFaultSwitch(NullLogger<EmailFaultSwitch>.Instance);
        fault.Set(true);

        var act = () => new FaultInjectingEmailSender(inner, fault).SendAsync(Welcome, Ct);

        await act.Should().ThrowAsync<MailServerUnavailableException>();
        inner.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task FaultInjecting_FaultOff_SendsThroughTheInnerSender()
    {
        var inner = new StubSender();
        var fault = new EmailFaultSwitch(NullLogger<EmailFaultSwitch>.Instance);

        await new FaultInjectingEmailSender(inner, fault).SendAsync(Welcome, Ct);

        inner.Sent.Should().ContainSingle().Which.Should().Be(Welcome);
    }

    #endregion

    #region The provider's senders

    [Fact]
    public async Task Recording_WaitsTheSimulatedLatency()
    {
        var sender = new RecordingEmailSender(Options.Create(new EmailOptions { SimulatedLatencyMs = 100 }));
        var stopwatch = Stopwatch.StartNew();

        await sender.SendAsync(Welcome, Ct);

        stopwatch.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(95));
    }

    [Fact]
    public async Task GmailApi_SendsTheMimeAsRaw_WithTheAccessToken()
    {
        var gmail = new StubGmailApi(HttpStatusCode.OK, """{"id":"18c1","threadId":"18c1"}""");
        var message = Welcome with { OutboxMessageId = Guid.Parse("019a8a3e-7c41-7b12-9d3e-5a1c2b3d4e5f") };

        await GmailApi(gmail).SendAsync(message, Ct);

        var request = gmail.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Post);
        request.Uri.Should().Be(new Uri("https://gmail.googleapis.com/gmail/v1/users/me/messages/send"));
        request.Authorization.Should().Be("Bearer access-token");
        // users.messages.send takes the whole email, base64url-encoded, in "raw"
        var raw = System.Buffers.Text.Base64Url.DecodeFromChars(request.Json.GetProperty("raw").GetString());
        var sent = await MimeMessage.LoadAsync(new MemoryStream(raw), Ct);
        sent.To.Mailboxes.Single().Address.Should().Be("jane.doe@example.com");
        sent.Subject.Should().Be("Welcome");
        sent.MessageId.Should().Be("019a8a3e-7c41-7b12-9d3e-5a1c2b3d4e5f@example.com");
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task GmailApi_BusyOrDown_ThrowsMailServerUnavailable_WithGmailsReason(HttpStatusCode status)
    {
        var gmail = new StubGmailApi(status, """{"error":{"code":503,"message":"The service is currently unavailable."}}""");

        var act = () => GmailApi(gmail).SendAsync(Welcome, Ct);

        await act.Should().ThrowAsync<MailServerUnavailableException>()
            .WithMessage($"*{(int)status} The service is currently unavailable.*");
    }

    [Fact]
    public async Task GmailApi_Unreachable_ThrowsMailServerUnavailable()
    {
        var act = () => GmailApi(new StubGmailApi(unreachable: true)).SendAsync(Welcome, Ct);

        await act.Should().ThrowAsync<MailServerUnavailableException>().WithMessage("*gmail.googleapis.com*");
    }

    [Fact]
    public async Task GmailApi_Refused_FailsWithGmailsReason_NotAsUnavailable()
    {
        // A refusal (a bad token, say) is this email's failure: the outbox goes on with the rest of the batch
        var gmail = new StubGmailApi(HttpStatusCode.Unauthorized, """{"error":{"code":401,"message":"Invalid Credentials"}}""");

        var act = () => GmailApi(gmail).SendAsync(Welcome, Ct);

        (await act.Should().ThrowAsync<Exception>()).Which.Should().NotBeOfType<MailServerUnavailableException>()
            .And.Subject.As<Exception>().Message.Should().Contain("401 Invalid Credentials");
    }

    [Fact]
    public void GmailApi_Mime_HasBothPartsTheInlineImageAndTheReplyTo()
    {
        var image = new InlineImage("wordmark@solaris", "image/png", [0x89, 0x50, 0x4e, 0x47]);
        var message = Welcome with
        {
            ReplyTo = new EmailAddress("jane.doe@example.com", "Jane Doe"),
            InlineImages = [image]
        };
        var settings = new EmailOptions { FromName = "Solaris", FromAddress = "office@example.com" };

        var mime = GmailApiEmailSender.BuildMime(message, settings);

        mime.From.Mailboxes.Single().Address.Should().Be("office@example.com");
        mime.To.Mailboxes.Single().Address.Should().Be("jane.doe@example.com");
        mime.ReplyTo.Mailboxes.Single().Address.Should().Be("jane.doe@example.com");
        mime.TextBody.Should().Be("Hello");
        mime.HtmlBody.Should().Be("<p>Hello</p>");
        // multipart/alternative: the text, then the HTML with its image (multipart/related)
        var alternative = mime.Body.Should().BeAssignableTo<Multipart>().Subject;
        alternative.ContentType.MimeType.Should().Be("multipart/alternative");
        var related = alternative[1].Should().BeAssignableTo<Multipart>().Subject;
        related.ContentType.MimeType.Should().Be("multipart/related");
        related.OfType<MimePart>().Single(p => p.ContentType.MimeType == "image/png").ContentId
            .Should().Be("wordmark@solaris");
    }

    [Fact]
    public void GmailApi_Mime_WithoutReplyTo_HasNone()
    {
        var mime = GmailApiEmailSender.BuildMime(Welcome,
            new EmailOptions { FromName = "Solaris", FromAddress = "office@example.com" });

        mime.ReplyTo.Count.Should().Be(0);
    }

    [Fact]
    public void GmailApi_Mime_FromTheOutbox_HasTheMessagesIdAsItsMessageId()
    {
        // A re-send after a crash carries the same Message-ID, so it can be recognised as the same email
        var id = Guid.Parse("019a8a3e-7c41-7b12-9d3e-5a1c2b3d4e5f");

        var mime = GmailApiEmailSender.BuildMime(Welcome with { OutboxMessageId = id },
            new EmailOptions { FromName = "Solaris", FromAddress = "office@example.com" });

        mime.MessageId.Should().Be("019a8a3e-7c41-7b12-9d3e-5a1c2b3d4e5f@example.com");
    }

    [Theory]
    [InlineData("Recording", typeof(RecordingEmailSender))]
    [InlineData("Gmail", typeof(GmailApiEmailSender))]
    public async Task WithoutTheHarness_TheSenderIsTheProviders(string provider, Type expected)
    {
        await using var services = BuildServices(harness: false, provider);
        await using var scope = services.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<IEmailSender>().Should().BeOfType(expected);
    }

    #endregion

    #region The harness, as Development wires it

    [Fact]
    public async Task Harness_TheOutermostSenderLogsEveryAcceptedEmail_AndTheFaultStopsThem()
    {
        await using var services = BuildServices(harness: true);
        await using var scope = services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        sender.Should().BeOfType<DeliveryLoggingEmailSender>();

        await sender.SendAsync(Welcome, Ct);
        services.GetRequiredService<EmailFaultSwitch>().Set(true);
        var act = () => sender.SendAsync(Welcome with { NotificationKey = "LeadWelcome:124" }, Ct);

        await act.Should().ThrowAsync<MailServerUnavailableException>();
        var keys = await Context.EmailDeliveries.AsNoTracking().Select(d => d.NotificationKey).ToListAsync(Ct);
        keys.Should().Equal("LeadWelcome:123");
    }

    [Fact]
    public async Task Harness_TheOutbox_LogsBothNotificationsOfALead_WithTheirMessageIds()
    {
        // The outbox's batch, through the senders Development wires: the P2 "after" counts these rows
        await SeedAsync(AddressFactory.CreateFakeAddress(id: 1));
        await SeedAsync(LeadFactory.CreateFakeLead(id: 123, addressId: 1, email: "jane.doe@example.com"));
        var lead = await Context.Leads.SingleAsync(Ct);
        var welcome = OutboxMessage.ForLead(lead, OutboxMessageType.LeadWelcome, DateTime.UtcNow);
        var alert = OutboxMessage.ForLead(lead, OutboxMessageType.SalesNewLeadAlert, DateTime.UtcNow);
        Context.OutboxMessages.AddRange(welcome, alert);
        await Context.SaveChangesAsync(Ct);
        await using var services = BuildServices(harness: true);
        await using var scope = services.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().SendDueAsync(Ct);

        var rows = await Context.EmailDeliveries.AsNoTracking().ToListAsync(Ct);
        rows.Select(d => (d.NotificationKey, d.Recipient, d.OutboxMessageId)).Should().BeEquivalentTo(new[]
        {
            ("LeadWelcome:123", "jane.doe@example.com", (Guid?)welcome.Id),
            ("SalesNewLeadAlert:123", "sales@example.com", (Guid?)alert.Id)
        });
    }

    [Theory]
    [InlineData(null, typeof(OutboxLeadNotifier))]
    [InlineData("Outbox", typeof(OutboxLeadNotifier))]
    [InlineData("Synchronous", typeof(SynchronousLeadNotifier))]
    public async Task Harness_TheLeadNotifier_IsTheConfiguredModes(string? mode, Type expected)
    {
        // The outbox unless a measurement asks for the P1 "before"
        await using var services = BuildServices(harness: true, notificationsMode: mode);
        await using var scope = services.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<ILeadNotifier>().Should().BeOfType(expected);
    }

    #endregion

    private ServiceProvider BuildServices(bool harness, string provider = "Recording", string? notificationsMode = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = ConnectionString,
            ["Jwt:Secret"] = new string('s', 32),
            ["Jwt:Issuer"] = "solaris-api",
            ["Jwt:Audience"] = "solaris-staff",
            ["Email:Provider"] = provider,
            ["Email:SimulatedLatencyMs"] = "0",
            ["Email:FromName"] = "Solaris",
            ["Email:FromAddress"] = "sales@example.com",
            ["Email:SiteUrl"] = "https://solaris.test",
            ["Email:Gmail:ClientId"] = "client-id",
            ["Email:Gmail:ClientSecret"] = "client-secret",
            ["Email:Gmail:RefreshToken"] = "refresh-token"
        };
        if (notificationsMode is not null)
            settings["Notifications:Mode"] = notificationsMode;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"))
            .AddInfrastructure(configuration);
        if (harness)
            services.AddMeasurementHarness();
        return services.BuildServiceProvider();
    }

    private sealed class StubSender(bool fails = false) : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (fails)
                throw new MailServerUnavailableException("The stub mail server is down.");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class StubGmailAuth : IGmailAuthService
    {
        public Task<string> GetAccessTokenAsync() => Task.FromResult("access-token");
    }

    private static GmailApiEmailSender GmailApi(StubGmailApi gmail) =>
        new(new HttpClient(gmail) { BaseAddress = GmailApiEmailSender.ApiAddress }, new StubGmailAuth(),
            Options.Create(new EmailOptions { FromName = "Solaris", FromAddress = "office@example.com" }));

    /// <summary>Gmail's API as the test needs it: one answer for every request, or no connection at all.</summary>
    private sealed class StubGmailApi(HttpStatusCode status = HttpStatusCode.OK, string body = "{}", bool unreachable = false)
        : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri, string? Authorization, System.Text.Json.JsonElement Json)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (unreachable)
                throw new HttpRequestException("Connection refused", new SocketException((int)SocketError.ConnectionRefused));
            var json = await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>(cancellationToken);
            Requests.Add((request.Method, request.RequestUri, request.Headers.Authorization?.ToString(), json));
            return new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
