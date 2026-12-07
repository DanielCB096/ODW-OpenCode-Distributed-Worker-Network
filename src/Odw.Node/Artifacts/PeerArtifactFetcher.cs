using Odw.Core.Model;
using Odw.Mcp.Abstractions;
using Odw.Node.Origins;
using Odw.Node.Peers;
using Odw.Node.Persistence.Tasks;

namespace Odw.Node.Artifacts;

/// <summary>Descarga artefactos del par que ejecutó una tarea de origen.</summary>
public sealed class PeerArtifactFetcher(
    TaskStore tasks,
    PeerRegistry peers,
    PeerApiClientFactory clients) : IArtifactFetcher
{
    public async Task<ArtifactContent?> FetchAsync(
        string taskId,
        string name,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var snapshot = tasks.Get(taskId, TaskRole.Origin);
        if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.CounterpartNode))
        {
            return null;
        }

        var registration = peers.GetRegistration(snapshot.CounterpartNode);
        if (registration is null || string.IsNullOrWhiteSpace(registration.Address))
        {
            return null;
        }

        using var client = clients.Create(registration);
        var artifact = await client.GetArtifactAsync(taskId, name, cancellationToken)
            .ConfigureAwait(false);

        return artifact is null
            ? null
            : new ArtifactContent(artifact.Name, artifact.ContentType, artifact.Bytes);
    }
}
