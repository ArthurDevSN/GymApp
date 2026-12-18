using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Common;
using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Views;

namespace GymTrack.Desktop.ViewModels;

/// <summary>Telas com "Salvar" (atalho Ctrl+S, ou ⌘S no macOS).</summary>
public interface ISaveable
{
    IAsyncRelayCommand SaveCommand { get; }
}

public abstract partial class BaseViewModel(AppServices services) : ObservableObject
{
    protected AppServices Services { get; } = services;
    protected INavigationService Navigation => Services.Navigation;
    protected IDialogService Dialogs => Services.Dialogs;

    [ObservableProperty] public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial bool IsRefreshing { get; set; }

    /// <summary>Verdadeiro após o primeiro carregamento (evita "piscar" de estados vazios).</summary>
    [ObservableProperty] public partial bool IsLoaded { get; set; }

    public WeightUnit Unit => Services.Settings.Current.WeightUnit;
    public string UnitSymbol => UnitConverter.Symbol(Unit);

    /// <summary>Quando verdadeiro, o botão voltar chama <see cref="RequestBackAsync"/> (ex.: alterações não salvas).</summary>
    public virtual bool InterceptsBack => false;

    public virtual Task RequestBackAsync() => Navigation.GoBackAsync();

    /// <summary>
    /// Chamado antes de a tela sair da pilha por outro caminho que não o botão voltar (ex.: clicar de novo na seção do menu).
    /// Retorne falso para manter a tela aberta.
    /// </summary>
    public virtual Task<bool> ConfirmLeaveAsync() => Task.FromResult(true);

    public async Task OnAppearingAsync()
    {
        try
        {
            await Services.Startup.EnsureInitializedAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            await OnStartupFailedAsync(ex);
            return;
        }
        OnPropertyChanged(nameof(UnitSymbol));
        await RunAsync(LoadAsync, showBusy: !IsLoaded);
        IsLoaded = true;
    }

    /// <summary>O banco não abriu. A tela de abertura mostra o erro com as opções de recuperação.</summary>
    protected virtual Task OnStartupFailedAsync(Exception ex) =>
        Dialogs.AlertAsync("Erro ao iniciar", $"Não foi possível abrir o banco de dados: {ex.Message}");

    public virtual void OnDisappearing() { }

    /// <summary>A janela perdeu o foco com esta tela aberta.</summary>
    public virtual void OnAppDeactivated() { }

    /// <summary>Grava imediatamente alterações com salvamento adiado (chamado antes de fechar a janela).</summary>
    public virtual Task FlushPendingAsync() => Task.CompletedTask;

    protected virtual Task LoadAsync() => Task.CompletedTask;

    /// <summary>Executa uma operação exibindo erros de validação/regra de negócio de forma amigável.</summary>
    protected async Task<bool> RunAsync(Func<Task> action, bool showBusy = true)
    {
        if (showBusy) IsBusy = true;
        try
        {
            await action();
            return true;
        }
        catch (ValidationException ex)
        {
            await Dialogs.AlertAsync("Verifique os dados", string.Join("\n", ex.Errors));
        }
        catch (DomainException ex)
        {
            await Dialogs.AlertAsync("Atenção", ex.Message);
        }
        catch (NotFoundException ex)
        {
            await Dialogs.AlertAsync("Não encontrado", ex.Message);
        }
        catch (BackupValidationException ex)
        {
            await Dialogs.AlertAsync("Backup inválido", ex.Message);
        }
        catch (OperationCanceledException)
        {
            // cancelado pelo usuário
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            CrashLog.Write(ex);
            await Dialogs.AlertAsync("Algo deu errado", ex.Message);
        }
        finally
        {
            if (showBusy) IsBusy = false;
        }
        return false;
    }

    protected static Dictionary<string, object> Params(params (string Key, object Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value);

    protected static Guid GetGuid(IDictionary<string, object> query, string key) =>
        query.TryGetValue(key, out var value) ? value switch
        {
            Guid g => g,
            string s when Guid.TryParse(s, out var parsed) => parsed,
            _ => Guid.Empty
        } : Guid.Empty;

    [RelayCommand]
    private async Task Refresh()
    {
        try
        {
            await RunAsync(LoadAsync, showBusy: false);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private Task OpenSettings() => Navigation.GoToAsync(nameof(SettingsPage));

    [RelayCommand]
    private Task Back() => RequestBackAsync();
}
