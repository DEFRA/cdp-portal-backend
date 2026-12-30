using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Services.TestSuites;
using Defra.Cdp.Backend.Api.Services.TestSuites.Models;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Defra.Cdp.Backend.Api.Endpoints;

public static class TestSuiteEndpoint
{
    public static void MapTestSuiteEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet("/test-run/{runId}", FindTestRun);
        app.MapGet("/test-run", FindTestRunsForSuite); // filter by test e.g. /test-run?name=foo-tests 
        app.MapPost("/test-run", CreateTestRun);
    }

    private static async Task<Results<NotFound, Ok<TestRun>>> FindTestRun([FromServices] ITestRunService testRunService, string runId,
        CancellationToken cancellationToken)
    {
        var result = await testRunService.FindTestRun(runId, cancellationToken);
        return result == null ? TypedResults.NotFound() : TypedResults.Ok(result);
    }

    private static async Task<Ok<Paginated<TestRun>>> FindTestRunsForSuite(
        [FromServices] ITestRunService testRunService,
        [AsParameters] TestRunMatcher matcher,
        [AsParameters] Pagination pagination,
        CancellationToken cancellationToken = default)
    {
        var result = await testRunService.FindTestRuns(
            matcher, 
            pagination.OffsetOrDefault(),
            pagination.PageOrDefault(TestRunService.DefaultPage),
            pagination.SizeOrDefault(TestRunService.DefaultPageSize), 
            cancellationToken);
        return TypedResults.Ok(result);
    }

    private static async Task<Created> CreateTestRun([FromServices] ITestRunService testRunService, TestRun testRun,
        CancellationToken cancellationToken)
    {
        await testRunService.CreateTestRun(testRun, cancellationToken);
        return TypedResults.Created($"test-run/{testRun.RunId}");
    }
}
