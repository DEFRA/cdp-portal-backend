namespace Defra.Cdp.Backend.Api.Services.TestSuites.Models;

// Used for linking an ECS event to a Test Run
public sealed record TestRunMatchIds(
    string TestSuite,
    string Environment,
    DateTime EventTime
);