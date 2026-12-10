using System.Reflection;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Desktop.Helpers;
using GymTrack.Infrastructure.Media;
using GymTrack.Infrastructure.Persistence;
using GymTrack.Infrastructure.Seed;
using Microsoft.Extensions.DependencyInjection;

namespace GymTrack.Desktop.Services;

/// <summary>
/// Inicialização única do app: migrações do banco (com cópia de segurança), biblioteca de exercícios,
/// cópia das mídias empacotadas, tema e restauração do cronômetro.
/// </summary>
public sealed class AppStartup(
    DatabaseInitializer database,
    StorageOptions storage,
    IMediaStorage mediaStorage,
    SettingsService settings,
    IServiceProvider services)
{
    /// <summary>Revisão das imagens empacotadas: incremente ao trocar arquivos de media/bundled sem mudar a versão do app.</summary>
    private const int BundledMediaRevision = 5; // 3: placeholders da versão para computador · 4: ilustrações dos exercícios · 5: GIFs animados

    private Task? _initialization;

    public bool IsInitialized => _initialization is { IsCompletedSuccessfully: true };

    public static string AppVersion =>
        typeof(AppStartup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(AppStartup).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public Task EnsureInitializedAsync()
    {
        if (_initialization is null || _initialization.IsFaulted)
            _initialization = InitializeAsync();
        return _initialization;
    }

    private async Task InitializeAsync()
    {
        MediaImage.Configure(mediaStorage);
        await Task.Run(async () =>
        {
            await database.InitializeAsync();
            await InstallBundledMediaAsync();
        });

        var current = await settings.GetAsync();
        ThemeHelper.Apply(current.Theme);
        services.GetRequiredService<RestTimerService>().Restore();
    }

    /// <summary>Copia placeholders e imagens empacotadas (recursos do executável) para a pasta local de mídia.</summary>
    private async Task InstallBundledMediaAsync()
    {
        var marker = Path.Combine(storage.MediaRootPath, "bundled", ".version");
        var version = $"{AppVersion}/m{BundledMediaRevision}";
        var files = ExerciseLibrarySeeder.BundledMediaFiles();
        var upToDate = File.Exists(marker) && await File.ReadAllTextAsync(marker) == version
                       && files.All(f => File.Exists(mediaStorage.GetFullPath(f)));
        if (upToDate) return;

        var assembly = typeof(AppStartup).Assembly;
        foreach (var relative in files)
        {
            await using var source = assembly.GetManifestResourceStream("media/" + relative.Replace('\\', '/'));
            if (source is null) continue; // listado no manifesto mas ausente do pacote: o app usa o placeholder do grupo
            var target = mediaStorage.GetFullPath(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var output = File.Create(target);
            await source.CopyToAsync(output);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        await File.WriteAllTextAsync(marker, version);
        MediaImage.ClearCache();
    }
}
