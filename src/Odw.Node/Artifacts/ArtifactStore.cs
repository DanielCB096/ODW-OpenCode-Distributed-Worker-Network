using System.Security.Cryptography;
using Odw.Core.Primitives;

namespace Odw.Node.Artifacts;

public sealed record StoredArtifact(string Name, long Bytes, string Sha256, string ContentType);

public sealed class ArtifactException(string message) : Exception(message);

/// <summary>
/// Almacén local de artefactos por tarea. Los archivos viven fuera del workspace y no los puede
/// leer <c>odw-agent</c>: la raíz cuelga de %PROGRAMDATA%\ODW, cuya ACL es del servicio.
/// </summary>
public sealed class ArtifactStore
{
    public const int MaxArtifactBytes = 2 * 1024 * 1024;
    public const int MaxNameLength = 64;

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly string _root;

    public ArtifactStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
    }

    public string Root => _root;

    public async Task<StoredArtifact> SaveAsync(
        string taskId,
        string name,
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken)
    {
        ValidateTaskId(taskId);
        ValidateName(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        if (content.Length > MaxArtifactBytes)
        {
            throw new ArtifactException(
                $"El artefacto {name} ocupa {content.Length} bytes; máximo {MaxArtifactBytes}.");
        }

        var directory = Path.Combine(_root, taskId);
        Directory.CreateDirectory(directory);

        var path = Path.Combine(directory, name);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            await File.WriteAllBytesAsync(temporary, content.ToArray(), cancellationToken)
                .ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(content.Span));
        return new StoredArtifact(name, content.Length, hash, contentType);
    }

    public bool TryGetPath(string taskId, string name, out string path)
    {
        path = string.Empty;
        if (!TryValidateTaskId(taskId) || !IsSafeName(name))
        {
            return false;
        }

        var candidate = Path.GetFullPath(Path.Combine(_root, taskId, name));
        var prefix = _root.EndsWith(Path.DirectorySeparatorChar)
            ? _root
            : _root + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(candidate))
        {
            return false;
        }

        path = candidate;
        return true;
    }

    public static bool IsSafeName(string? name)
        => !string.IsNullOrWhiteSpace(name)
           && name.Length <= MaxNameLength
           && name is not ("." or "..")
           && name.All(character => char.IsAsciiLetterOrDigit(character)
                                    || character is '.' or '_' or '-')
           && !ReservedNames.Contains(name.Split('.')[0]);

    public static void ValidateTaskId(string taskId)
    {
        if (!TryValidateTaskId(taskId))
        {
            throw new ArtifactException("task_id no es un ULID válido.");
        }
    }

    public static void ValidateName(string name)
    {
        if (!IsSafeName(name))
        {
            throw new ArtifactException(
                "Nombre de artefacto inválido (1-64: letras, dígitos, '.', '_' o '-').");
        }
    }

    private static bool TryValidateTaskId(string? taskId)
        => !string.IsNullOrWhiteSpace(taskId) && Ulid.TryParse(taskId, out _);
}
