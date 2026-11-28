using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Dsr.Architecture.Api.ProblemDetails;

namespace Dsr.Architecture.Api.DependencyInjection;

/// <summary>
/// DI helper that wires <see cref="OutcomeProblemDetailsMapper"/> into
/// ASP.NET Core's built-in <c>ProblemDetails</c> service so that
/// unhandled exceptions and status-code-only responses are enriched
/// with the framework's catalog-backed codes/categories.
/// </summary>
public static class OutcomeProblemDetailsServiceCollectionExtensions
{
    /// <summary>
    /// Registers ASP.NET Core ProblemDetails with framework-aware
    /// enrichment. Consumers who already register
    /// <c>services.AddProblemDetails()</c> can call this to apply
    /// DSR extensions on top.
    /// </summary>
    public static IServiceCollection AddOutcomeProblemDetails(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ctx =>
            {
                // Echo the request's trace id / W3C traceparent so consumer
                // dashboards can correlate the ProblemDetails response with
                // the originating trace.
                var activity = System.Diagnostics.Activity.Current;
                if (activity is not null)
                    ctx.ProblemDetails.Extensions["traceId"] = activity.Id;

                // Preserve correlation id inherited at ingress.
                if (ctx.HttpContext.Request.Headers.TryGetValue("X-Correlation-Id", out var cid) &&
                    !string.IsNullOrEmpty(cid))
                {
                    ctx.ProblemDetails.Extensions["correlationId"] = cid.ToString();
                }
            };
        });

        return services;
    }
}
