using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

namespace WebAPI.Startup;

/// <summary>
/// The <c>StaffApp</c> section: where the built staff app is, when the API serves it itself (a host with one
/// container, docs/operations.md, Deployment). Unset, the API serves no files: locally Vite serves the app, and behind
/// Caddy, Caddy does.
/// </summary>
public sealed class StaffAppSettings
{
    public const string SectionName = "StaffApp";

    /// <summary><c>StaffApp__Root</c>: the folder the staff app's build wrote (its <c>index.html</c> and <c>assets/</c>).</summary>
    public string? Root { get; set; }
}

/// <summary>
/// The staff app under <c>/crm/</c> on the API's own origin (ADR 7), as Caddy serves it in the compose deploy: a file
/// when one exists, the app's <c>index.html</c> for any of its routes; <c>/</c> and <c>/crm</c> redirect to
/// <c>/crm/</c>. The files are open to anyone, as the sign-in page must be; the data stays behind the API's checks.
/// </summary>
public static class StaffApp
{
    public const string PathBase = "/crm";

    public static IServiceCollection AddStaffApp(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<StaffAppSettings>()
            .Bind(configuration.GetSection(StaffAppSettings.SectionName))
            .Validate(settings => settings.Root is null || File.Exists(Path.Combine(settings.Root, "index.html")),
                "StaffApp:Root must be the staff app's build folder, with its index.html.")
            .ValidateOnStart();
        // Only the app's files are compressed (UseStaffApp): compressing the API's answers, which carry secrets, would
        // open them to BREACH
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
        });
        return services;
    }

    public static WebApplication UseStaffApp(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<StaffAppSettings>>().Value.Root is not { } root)
            return app;
        var files = new PhysicalFileProvider(Path.GetFullPath(root));

        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (IsRead(context.Request) && (path == "/" || path == PathBase))
            {
                context.Response.Redirect(PathBase + "/" + context.Request.QueryString);
                return;
            }
            await next(context);
        });

        app.UseWhen(context => context.Request.Path.StartsWithSegments(PathBase), branch =>
        {
            branch.UseResponseCompression();
            branch.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = files,
                RequestPath = PathBase,
                OnPrepareResponse = file => file.Context.Response.Headers.CacheControl =
                    file.Context.Request.Path.StartsWithSegments(PathBase + "/assets")
                        // Vite names each built file after its content, so a file never changes under its name
                        ? "public, max-age=31536000, immutable"
                        // Checked again on each visit, so a new release shows at once
                        : "no-cache"
            });
            // Any other path of the app is one of its routes: its index.html, which the app's router reads
            branch.Use(async (context, next) =>
            {
                if (!IsRead(context.Request))
                {
                    await next(context);
                    return;
                }
                var index = files.GetFileInfo("index.html");
                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.Headers.CacheControl = "no-cache";
                context.Response.ContentLength = index.Length;
                if (HttpMethods.IsHead(context.Request.Method))
                    return;
                await context.Response.SendFileAsync(index, context.RequestAborted);
            });
        });
        return app;
    }

    /// <summary>
    /// The headers every answer carries, as Caddy sets them in the compose deploy: no MIME sniffing, no framing, the
    /// referrer's origin only to other sites; HSTS outside Development (on HTTPS requests only, the framework's rule).
    /// </summary>
    public static WebApplication UseSecurityHeaders(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
            app.UseHsts();
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                return Task.CompletedTask;
            });
            await next(context);
        });
        return app;
    }

    private static bool IsRead(HttpRequest request) => HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method);
}
