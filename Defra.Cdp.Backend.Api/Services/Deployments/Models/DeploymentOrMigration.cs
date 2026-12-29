using Defra.Cdp.Backend.Api.Services.Migrations;

namespace Defra.Cdp.Backend.Api.Services.Deployments.Models;

public class DeploymentOrMigration
{
    public Deployment? Deployment { get; set; }
    public DatabaseMigration? Migration { get; set; }
    public DateTime Created { get; set; }
}