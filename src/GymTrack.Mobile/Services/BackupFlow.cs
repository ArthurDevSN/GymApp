using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Application.Sync;
using GymTrack.Application.Text;

namespace GymTrack.Mobile.Services;

/// <summary>
/// Exportar e restaurar o backup completo (todos os perfis). Usado nas Configurações, antes de excluir um perfil
/// e na criação do primeiro perfil (quem troca de aparelho restaura o backup do aparelho antigo).
/// </summary>
public sealed class BackupFlow(
    IBackupService backup,
    IFileExporter exporter,
    ShareService share,
    IDialogService dialogs,
    ProfileService profiles,
    RestTimerService timer,
    SyncService sync)
{
    /// <summary>Gera o backup e oferece salvar no aparelho ou compartilhar. Falso se a pessoa desistiu.</summary>
    public async Task<bool> ExportAsync()
    {
        var folder = Path.Combine(FileSystem.CacheDirectory, "exports");
        var path = await backup.CreateBackupAsync(folder);
        return await ShareOrSaveAsync(path, "application/zip", "Backup do GymTrack");
    }

    /// <summary>Grava o CSV (UTF-8 com BOM, para abrir certo em planilhas) e oferece salvar ou compartilhar.</summary>
    public async Task<bool> ShareCsvAsync(string content, string name, string title)
    {
        var folder = Directory.CreateDirectory(Path.Combine(FileSystem.CacheDirectory, "exports")).FullName;
        var path = Path.Combine(folder, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        await File.WriteAllTextAsync(path, content, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return await ShareOrSaveAsync(path, "text/csv", title);
    }

    /// <summary>Grava o PDF e oferece salvar ou compartilhar.</summary>
    public async Task<bool> SharePdfAsync(byte[] content, string name, string title)
    {
        var folder = Directory.CreateDirectory(Path.Combine(FileSystem.CacheDirectory, "exports")).FullName;
        var path = Path.Combine(folder, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
        await File.WriteAllBytesAsync(path, content);
        return await ShareOrSaveAsync(path, "application/pdf", title);
    }

    public async Task<bool> ShareOrSaveAsync(string path, string mime, string title)
    {
        var save = exporter.SaveOptionLabel;
        const string send = "Compartilhar (nuvem, e-mail, mensagens...)";
        var choice = await dialogs.ChooseAsync($"{title} gerado", [save, send]);
        if (choice == save)
        {
            var location = await exporter.SaveAsync(path, Path.GetFileName(path), mime);
            await dialogs.AlertAsync("Arquivo salvo", $"Salvo em {location}. Guarde uma cópia fora do aparelho para maior segurança.");
            return true;
        }
        if (choice == send)
        {
            await share.ShareFileAsync(path, title, mime);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Escolhe o arquivo, mostra o que há nele e quais perfis serão substituídos e restaura. Verdadeiro se restaurou:
    /// quem chama recomeça a abertura do app (<see cref="ProfileFlow.RestartAsync"/>), porque os perfis mudaram.
    /// </summary>
    public async Task<bool> RestoreAsync()
    {
        var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Selecione o backup do GymTrack (.zip)" });
        if (file is null) return false;

        var folder = Directory.CreateDirectory(Path.Combine(FileSystem.CacheDirectory, "imports")).FullName;
        var local = Path.Combine(folder, $"restore-{Guid.NewGuid():N}.zip");
        await using (var source = await file.OpenReadAsync())
        await using (var target = File.Create(local))
            await source.CopyToAsync(target);

        try
        {
            var info = await backup.InspectAsync(local);
            var current = await profiles.ListAsync();
            var created = info.CreatedAtUtc.ToLocalTime();
            var replaced = current.Count == 0
                ? "Este aparelho ainda não tem dados: o backup só será carregado."
                : $"TODOS os dados atuais serão substituídos, inclusive {Names("o perfil", "os perfis", current.Select(p => p.Name))}. " +
                  "Antes disso, um backup de segurança automático dos dados atuais será criado no aparelho.";
            var message =
                $"Backup de {created:dd/MM/yyyy HH:mm} (app {info.AppVersion}).\n\n" +
                $"• {Names("Perfil", "Perfis", info.ProfileNames)}\n" +
                $"• {info.Programs} programa(s) e {info.Templates} ficha(s)\n" +
                $"• {info.Sessions} treino(s) e {info.Sets} série(s)\n" +
                $"• {info.Exercises} exercício(s) e {info.MediaFiles} imagem(ns)\n" +
                $"• {info.BodyMeasurements} registro(s) de peso, {info.MeasurementDays} dia(s) de medidas e {info.ProgressPhotos} foto(s) de evolução\n" +
                $"• {info.ActivityDays} dia(s) de atividade e {info.ActivitySessions} atividade(s) física(s)\n" +
                $"• {info.FoodDays} dia(s) de alimentação, {info.CustomFoods} alimento(s) personalizado(s) e {info.WaterDays} dia(s) de hidratação\n\n" +
                replaced +
                (sync.IsAvailable ? "\n\n" + SyncText.RestoreNote : "");
            if (!await dialogs.ConfirmAsync("Restaurar backup?", message, "Restaurar", "Cancelar")) return false;

            timer.Cancel();
            // Nenhuma sincronização roda durante a restauração; ela desliga a sincronização de todos os perfis.
            await using (await sync.PauseAsync())
                await backup.RestoreAsync(local);
            return true;
        }
        finally
        {
            if (File.Exists(local)) File.Delete(local);
        }
    }

    /// <summary>"o perfil “Ana”" ou "os perfis “Ana”, “Bia” e “Caio”".</summary>
    private static string Names(string singular, string plural, IEnumerable<string> names)
    {
        var list = names.Select(n => $"“{n}”").ToList();
        return list.Count switch
        {
            0 => $"{plural}: nenhum",
            1 => $"{singular} {list[0]}",
            _ => $"{plural} {string.Join(", ", list[..^1])} e {list[^1]}"
        };
    }
}
