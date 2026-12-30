using System.Text.RegularExpressions;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Utils;
using MongoDB.Bson;
using MongoDB.Driver;
using Type = Defra.Cdp.Backend.Api.Services.Entities.Model.Type;


namespace Defra.Cdp.Backend.Api.Services.Entities;

public record EntityMatcher(
    string? Name = null,
    string[]? Names = null,
    string? PartialName = null,
    string[]? TeamIds = null,
    string? Environment = null,
    bool HasPostgres = false,
    Type[]? Types = null,
    SubType? SubType = null,
    Status[]? Statuses = null
    )
{
    public FilterDefinition<Entity> Match()
    {
        var builder = Builders<Entity>.Filter;
        var filter = builder.Empty;

        if (Name != null)
        {
            filter &= builder.Eq(t => t.Name, Name);
        }
        else if (PartialName != null)
        {
            filter &= builder.Regex(t => t.Name, new BsonRegularExpression(Regex.Escape(PartialName), "i"));
        } 
        else if (Names != null)
        {
            filter &= builder.In(t => t.Name, Names);
        }

        if (TeamIds is { Length: > 0 })
        {
            filter &= builder.AnyIn(new StringFieldDefinition<Entity>("teams.teamId"), TeamIds);
        }

        if (Environment != null)
        {
            filter &= builder.Exists(t => t.Environments[Environment]);
        }

        if (Types is { Length: > 0 })
        {
            filter &= builder.In(t => t.Type, Types);
        }

        if (SubType != null)
        {
            filter &= builder.Eq(t => t.SubType, SubType);
        }

        if (HasPostgres)
        {
            // Without an environment, a database in any of them counts
            string[] environments = Environment != null ? [Environment] : CdpEnvironments.Environments;
            filter &= builder.Or(environments.Select(env =>
                builder.Ne(t => t.Environments[env].SqlDatabase, null)));
        }

        if (Statuses is { Length: > 0 })
        {
            filter &= builder.In(t => t.Status, Statuses);
        }

        return filter;
    }
}