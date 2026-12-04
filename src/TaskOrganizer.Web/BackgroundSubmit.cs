namespace TaskOrganizer.Web;

/// <summary>
/// Lets the page script post a form in the background. In Edge's installed-app window, a form post
/// that answers with a redirect opens a new blank window, so the script posts with fetch instead.
/// For those requests a redirect is handed back as data (204 plus X-Redirect-To) rather than followed,
/// and the script then loads that address the ordinary way. Every other request is untouched.
/// </summary>
public static class BackgroundSubmit
{
    public const string RequestHeader = "X-Fetch-Submit";
    public const string RedirectHeader = "X-Redirect-To";

    public static IApplicationBuilder UseBackgroundSubmit(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            if (HttpMethods.IsPost(context.Request.Method) && context.Request.Headers[RequestHeader] == "1")
            {
                context.Response.OnStarting(() =>
                {
                    if (context.Response.StatusCode is >= 300 and < 400 && context.Response.Headers.Location.Count > 0)
                    {
                        context.Response.Headers[RedirectHeader] = context.Response.Headers.Location.ToString();
                        context.Response.Headers.Remove("Location");
                        context.Response.StatusCode = StatusCodes.Status204NoContent;
                    }

                    return Task.CompletedTask;
                });
            }

            await next();
        });
    }
}
