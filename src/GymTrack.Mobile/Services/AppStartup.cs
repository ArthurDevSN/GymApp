using System.Globalization;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Infrastructure.Media;
using GymTrack.Infrastructure.Persistence;
using GymTrack.Infrastructure.Seed;
using GymTrack.Mobile.Helpers;

namespace GymTrack.Mobile.Services;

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
    private Task? _initialization;

    public bool IsInitialized => _initialization is { IsCompletedSuccessfully: true };

    public Task EnsureInitializedAsync()
    {
        if (_initialization is null || _initialization.IsFaulted)
            _initialization = InitializeAsync();
        return _initialization;
    }

    private async Task InitializeAsync()
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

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

    /// <summary>Revisão das imagens empacotadas: incremente ao trocar arquivos de media/bundled sem mudar a versão do app.</summary>
    private const int BundledMediaRevision = 4; // 2: placeholders no tema dourado · 3: ilustrações dos exercícios · 4: GIFs animados

    /// <summary>Copia placeholders e imagens empacotadas para a pasta local de mídia (uma vez por versão do app).</summary>
    private async Task InstallBundledMediaAsync()
    {
        var marker = Path.Combine(storage.MediaRootPath, "bundled", ".version");
        var version = $"{AppInfo.Current.VersionString}.{AppInfo.Current.BuildString}/m{BundledMediaRevision}";
        var files = ExerciseLibrarySeeder.BundledMediaFiles();
        var upToDate = File.Exists(marker) && await File.ReadAllTextAsync(marker) == version
                       && files.All(f => File.Exists(mediaStorage.GetFullPath(f)));
        if (upToDate) return;

        foreach (var relative in files)
        {
            var target = mediaStorage.GetFullPath(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            try
            {
                await using var source = await FileSystem.OpenAppPackageFileAsync("media/" + relative);
                await using var output = File.Create(target);
                await source.CopyToAsync(output);
            }
            catch (FileNotFoundException)
            {
                // Arquivo listado no manifesto mas ausente do pacote: o app usa o placeholder do grupo.
            }
        }
#if ANDROID
        // Mesmos caminhos com conteúdo novo: o cache de imagens do Android mostraria as versões antigas.
        // (Este método roda fora da thread de interface, como o Glide exige.)
        Platforms.Android.ImageCache.ClearDisk();
#endif
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        await File.WriteAllTextAsync(marker, version);
    }
}
