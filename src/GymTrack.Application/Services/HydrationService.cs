using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>Água consumida: registros do dia (atalhos de 200, 300 e 500 ml ou quantidade digitada), meta e histórico.</summary>
public sealed class HydrationService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>Dias do histórico da tela de hidratação.</summary>
    public const int HistoryDays = 30;

    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>O dia escolhido e os 30 dias até ele (só os dias com registro entram no histórico).</summary>
    public async Task<HydrationOverview> GetOverviewAsync(DateOnly date, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var from = date.AddDays(-(HistoryDays - 1));
        var entries = await uow.WaterEntries.ListAsync(from, date, ct);
        var goal = (await uow.Settings.GetAsync(ct)).DailyWaterGoalMl;
        return new HydrationOverview(
            ToDay(date, entries, goal),
            HydrationRules.DailyTotals(entries).Select(d => new DailyValue(d.Date, d.TotalMl)).ToList(),
            goal,
            from,
            date);
    }

    /// <summary>
    /// Registra água num dia. Sem horário, usa o horário atual (num dia passado, o mesmo horário daquele dia).
    /// </summary>
    public async Task<Guid> AddAsync(DateOnly date, int amountMl, TimeOnly? time = null, CancellationToken ct = default)
    {
        var loggedAt = LoggedAt(date, time ?? TimeOnly.FromDateTime(clock.LocalNow));
        Validate(date, amountMl, loggedAt);
        await using var uow = await uowFactory.CreateAsync();
        var now = clock.UtcNow;
        var entry = new WaterEntry { Date = date, LoggedAt = loggedAt, AmountMl = amountMl, CreatedAt = now, UpdatedAt = now };
        uow.WaterEntries.Add(entry);
        await uow.SaveChangesAsync(ct);
        return entry.Id;
    }

    /// <summary>Corrige a quantidade e o horário de um registro (o dia continua o mesmo).</summary>
    public async Task UpdateAsync(Guid id, int amountMl, TimeOnly time, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entry = await uow.WaterEntries.GetAsync(id, ct) ?? throw new NotFoundException("Registro não encontrado.");
        var loggedAt = LoggedAt(entry.Date, time);
        Validate(entry.Date, amountMl, loggedAt);
        entry.AmountMl = amountMl;
        entry.LoggedAt = loggedAt;
        entry.IsSample = false; // corrigido por quem usa o app: deixa de ser exemplo
        entry.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entry = await uow.WaterEntries.GetAsync(id, ct) ?? throw new NotFoundException("Registro não encontrado.");
        uow.WaterEntries.Remove(entry);
        await uow.SaveChangesAsync(ct);
    }

    internal static HydrationDay ToDay(DateOnly date, IEnumerable<WaterEntry> entries, int? goalMl)
    {
        var ofDay = entries.Where(e => e.Date == date).OrderBy(e => e.LoggedAt).ToList();
        return new HydrationDay(date, ofDay.Select(WaterEntryItem.From).ToList(), HydrationRules.Total(ofDay), goalMl);
    }

    private DateTime LoggedAt(DateOnly date, TimeOnly time) => clock.ToUtc(date.ToDateTime(time));

    private void Validate(DateOnly date, int amountMl, DateTime loggedAtUtc) =>
        new Validator()
            .Must(date.Year >= 1900, "Informe uma data válida.")
            .Must(date <= clock.Today, "A data não pode estar no futuro.")
            .Must(loggedAtUtc <= clock.UtcNow + FutureTolerance, "O horário não pode estar no futuro.")
            .Must(HydrationRules.IsValidAmount(amountMl),
                $"A quantidade deve ser de {Labels.Integer(HydrationRules.MinEntryMl)} a {Labels.Integer(HydrationRules.MaxEntryMl)} ml.")
            .ThrowIfInvalid();
}
