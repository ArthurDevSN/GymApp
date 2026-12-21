using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Desktop.Helpers;

namespace GymTrack.Desktop.Services;

/// <summary>
/// Exportar e restaurar o backup completo (todos os perfis). Usado nas Configurações, antes de excluir um perfil
/// e na criação do primeiro perfil (quem troca de computador restaura o backup do anterior ou do celular).
/// Também salva as planilhas CSV (Configurações e Integrações).
/// </summary>
public sealed class BackupFlow(
    IBackupService backup,
    FileDialogService files,
    IDialogService dialogs,
    ProfileService profiles,
    RestTimerService timer)
{
    /// <summary>Pergunta onde salvar, gera o backup e mostra onde ficou. Falso se a pessoa desistiu.</summary>
    public async Task<bool> ExportAsync()
    {
        var saved = await files.SaveGeneratedAsync($"gymtrack-backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
            "Salvar backup do GymTrack", "Backup do GymTrack", ".zip",
            folder => backup.CreateBackupAsync(folder));
        if (saved is null) return false;
        await dialogs.AlertAsync("Backup salvo",
            $"Arquivo salvo em:\n{saved}\n\nGuarde uma cópia fora deste computador (pen drive, nuvem...) para maior segurança. " +
            "O mesmo arquivo pode ser restaurado no GymTrack do celular.");
        return true;
    }

    /// <summary>
    /// Pergunta onde salvar e só então gera o CSV (UTF-8 com BOM, para abrir certo em planilhas). Falso se a pessoa desistiu.
    /// </summary>
    public async Task<bool> SaveCsvAsync(string name, string title, Func<Task<string>> build)
    {
        var saved = await files.SaveGeneratedAsync($"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.csv", title, "Planilha CSV", ".csv",
            async folder =>
            {
                var content = await build();
                var path = Path.Combine(folder, $"{name}.csv");
                await File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                return path;
            });
        return saved is not null;
    }

    /// <summary>
    /// Escolhe o arquivo, mostra o que há nele e quais perfis serão substituídos e restaura. Verdadeiro se restaurou:
    /// quem chama recomeça a abertura do app (<see cref="ProfileFlow.RestartAsync"/>), porque os perfis mudaram.
    /// </summary>
    public async Task<bool> RestoreAsync()
    {
        var local = await files.OpenCopyAsync("Selecione o backup do GymTrack (.zip)", "Backup do GymTrack", ".zip");
        if (local is null) return false;
        try
        {
            var info = await backup.InspectAsync(local);
            var current = await profiles.ListAsync();
            var created = info.CreatedAtUtc.ToLocalTime();
            var replaced = current.Count == 0
                ? "Este computador ainda não tem dados: o backup só será carregado."
                : $"TODOS os dados atuais serão substituídos, inclusive {Names("o perfil", "os perfis", current.Select(p => p.Name))}. " +
                  "Antes disso, um backup de segurança automático dos dados atuais será criado neste computador.";
            var message =
                $"Backup de {created:dd/MM/yyyy HH:mm} (app {info.AppVersion}).\n\n" +
                $"• {Names("Perfil", "Perfis", info.ProfileNames)}\n" +
                $"• {info.Programs} programa(s) e {info.Templates} ficha(s)\n" +
                $"• {info.Sessions} treino(s) e {info.Sets} série(s)\n" +
                $"• {info.Exercises} exercício(s) e {info.MediaFiles} imagem(ns)\n" +
                $"• {info.BodyMeasurements} registro(s) de peso, {info.MeasurementDays} dia(s) de medidas e {info.ProgressPhotos} foto(s) de evolução\n" +
                $"• {info.ActivityDays} dia(s) de atividade e {info.ActivitySessions} atividade(s) física(s)\n" +
                $"• {info.FoodDays} dia(s) de alimentação, {info.CustomFoods} alimento(s) personalizado(s) e {info.WaterDays} dia(s) de hidratação\n\n" +
                replaced;
            if (!await dialogs.ConfirmAsync("Restaurar backup?", message, current.Count == 0 ? "Restaurar" : "Substituir dados", "Cancelar"))
                return false;

            timer.Cancel();
            await backup.RestoreAsync(local);
            MediaImage.ClearCache();
            return true;
        }
        finally
        {
            try { File.Delete(local); }
            catch (IOException) { /* temporário */ }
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
