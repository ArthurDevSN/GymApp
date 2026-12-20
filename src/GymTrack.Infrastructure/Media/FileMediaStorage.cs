using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;

namespace GymTrack.Infrastructure.Media;

/// <summary>Caminhos de armazenamento local (fornecidos pelo app MAUI ou pelos testes).</summary>
public sealed class StorageOptions
{
    public required string DatabasePath { get; init; }
    public required string MediaRootPath { get; init; }

    /// <summary>Backups internos automáticos (antes de migrações e restaurações).</summary>
    public required string BackupsPath { get; init; }

    public string AppVersion { get; init; } = "1.0.0";
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime LocalNow => DateTime.Now;
    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public DateTime ToUtc(DateTime local)
    {
        var zone = TimeZoneInfo.Local;
        var wall = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // Hora que não existe (pulada na entrada do horário de verão): vale a hora seguinte.
        if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(wall, zone);
    }

    public DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.Local);
}

/// <summary>Mídias em disco: "bundled/" (copiadas do pacote do app) e "user/" (importadas da galeria).</summary>
public sealed class FileMediaStorage(StorageOptions options) : IMediaStorage
{
    private static readonly HashSet<string> AllowedExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];
    private const long MaxBytes = 25 * 1024 * 1024;

    public string RootPath => options.MediaRootPath;

    public string GetFullPath(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(RootPath, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.GetFullPath(RootPath);
        if (!full.StartsWith(root, StringComparison.Ordinal))
            throw new InvalidOperationException("Caminho de mídia inválido.");
        return full;
    }

    public bool Exists(string relativePath) => File.Exists(GetFullPath(relativePath));

    public async Task<string> SaveUserImageAsync(Stream content, string extension, CancellationToken ct = default)
    {
        var ext = (extension.StartsWith('.') ? extension : "." + extension).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            throw new ValidationException(["Formato de imagem não suportado. Use JPG, PNG, WEBP ou GIF."]);

        var relative = $"{MediaPaths.UserFolder}/{Guid.CreateVersion7():N}{ext}";
        var full = GetFullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        try
        {
            await using var file = File.Create(full);
            await content.CopyToAsync(file, ct);
            if (file.Length == 0 || file.Length > MaxBytes)
                throw new ValidationException(["A imagem deve ter entre 1 byte e 25 MB."]);
        }
        catch
        {
            if (File.Exists(full)) File.Delete(full);
            throw;
        }
        return relative;
    }

    public IReadOnlyList<string> ListUserFiles()
    {
        var folder = Path.Combine(RootPath, MediaPaths.UserFolder);
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(RootPath, f).Replace(Path.DirectorySeparatorChar, '/'))
            .ToList();
    }
}
