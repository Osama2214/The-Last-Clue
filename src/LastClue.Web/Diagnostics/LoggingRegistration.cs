namespace LastClue.Web.Diagnostics;

internal static class LoggingRegistration
{
    public static ILoggingBuilder AddSafeRequestLogging(this ILoggingBuilder logging)
    {
        logging.ClearProviders();
        logging.AddJsonConsole(options => options.IncludeScopes = true);
        // Framework HTTP logs can include query strings, route values or raw exception messages.
        // The application emits its own safe request and failure events instead.
        logging.AddFilter("Microsoft.AspNetCore", LogLevel.None);
        // Semantic Kernel and the Gemini connector can log prompt and response content at Debug
        // or Information. The case prompt is fictional, but provider payloads still never belong
        // in application logs.
        logging.AddFilter("Microsoft.SemanticKernel", LogLevel.Warning);
        logging.AddFilter("Microsoft.SemanticKernel.Connectors.Google", LogLevel.Warning);
        return logging;
    }
}
