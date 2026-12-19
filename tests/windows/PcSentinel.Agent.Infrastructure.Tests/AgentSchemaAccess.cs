using PcSentinel.Agent.Infrastructure.Storage;

namespace PcSentinel.Agent.Infrastructure.Tests;

internal static class AgentSchemaAccess
{
    public static string Version1 => AgentSchema.Migrations[0];
}
