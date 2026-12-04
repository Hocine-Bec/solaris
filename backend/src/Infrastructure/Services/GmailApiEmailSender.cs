using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Common.Exceptions;
using Application.Common.Models;
using Application.Interfaces.Services;
using Infrastructure.Settings;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Infrastructure.Services;

/// <summary>
/// Sends through Gmail's API (<c>users.messages.send</c>) over HTTPS, with a Gmail OAuth2 access token. HTTPS rather
/// than SMTP because hosts often block the SMTP ports (Render's free plan blocks 25, 465 and 587).
/// </summary>
public sealed class GmailApiEmailSender(HttpClient http, IGmailAuthService authService, IOptions<EmailOptions> options)
    : IEmailSender
{
    /// <summary>The named <see cref="HttpClient"/> it sends with, its address Gmail's API.</summary>
    public const string HttpClientName = "gmail-api";

    public static readonly Uri ApiAddress = new("https://gmail.googleapis.com/");

    private const string SendPath = "gmail/v1/users/me/messages/send";

    private readonly EmailOptions _settings = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var mime = BuildMime(message, _settings);
        using var raw = new MemoryStream();
        await mime.WriteToAsync(raw, cancellationToken);

        var accessToken = await authService.GetAccessTokenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, SendPath)
        {
            Content = JsonContent.Create(new { raw = Base64Url.EncodeToString(raw.ToArray()) })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new MailServerUnavailableException($"Gmail's API ({http.BaseAddress?.Host}) can't be reached.", ex);
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
                return;
            var reason = await ReasonAsync(response, cancellationToken);
            // Busy or down: the email waits with the rest of the batch (BR-N2)
            if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                throw new MailServerUnavailableException($"Gmail's API is unavailable: {(int)response.StatusCode} {reason}");
            throw new InvalidOperationException($"Gmail's API refused the email: {(int)response.StatusCode} {reason}");
        }
    }

    /// <summary>Gmail's own words for an error (<c>error.message</c>), or the status's.</summary>
    private static async Task<string> ReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (body.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var text))
                return text.GetString() ?? response.ReasonPhrase ?? "";
        }
        catch (JsonException)
        {
            // Not Gmail's JSON (a proxy's page, say): the status says enough
        }
        return response.ReasonPhrase ?? "";
    }

    /// <summary>
    /// The email as MIME: the plain text and the HTML as alternatives, the HTML's images inside the email with it, a
    /// <c>Reply-To</c> when the message has one, and, from the outbox, its message's id as the Message-ID (a re-send
    /// after a crash carries the same one).
    /// </summary>
    public static MimeMessage BuildMime(EmailMessage message, EmailOptions settings)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        mime.To.Add(new MailboxAddress(message.ToName, message.ToAddress));
        if (message.ReplyTo is { } replyTo)
            mime.ReplyTo.Add(new MailboxAddress(replyTo.Name, replyTo.Address));
        mime.Subject = message.Subject;
        if (message.OutboxMessageId is { } id)
            mime.MessageId = $"{id}@{settings.FromAddress[(settings.FromAddress.LastIndexOf('@') + 1)..]}";

        var body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody };
        foreach (var image in message.InlineImages)
        {
            var part = body.LinkedResources.Add(image.ContentId, image.Content, ContentType.Parse(image.MediaType));
            part.ContentId = image.ContentId;
        }
        mime.Body = body.ToMessageBody();
        return mime;
    }
}
