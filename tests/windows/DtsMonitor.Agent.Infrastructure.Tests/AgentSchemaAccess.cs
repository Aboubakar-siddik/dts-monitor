using DtsMonitor.Agent.Infrastructure.Storage;

namespace DtsMonitor.Agent.Infrastructure.Tests;

internal static class AgentSchemaAccess
{
    public static string Version1 => AgentSchema.Migrations[0];
}
