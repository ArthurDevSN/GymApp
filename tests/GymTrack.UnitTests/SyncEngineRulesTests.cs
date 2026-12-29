using System.Collections.Concurrent;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Sync;
using GymTrack.Application.Text;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Sync;

namespace GymTrack.UnitTests;

/// <summary>
/// Sincronização, etapa S3 (docs/sincronizacao.md, seção 12): quando sincronizar e quanto esperar, detecção das mudanças,
/// quem vale num conflito, endereço do servidor, nome do aparelho, cofre da chave e textos da tela.
/// </summary>
public class SyncEngineRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);
    private static readonly AccountKey FixedKey = AccountKey.FromSecret(Enumerable.Range(0, 16).Select(i => (byte)i).ToArray());

    // ---- Quando sincronizar ----

    [Fact]
    public void Button_always_syncs_even_while_waiting_after_failures()
    {
        Assert.True(SyncSchedule.IsDue(SyncTrigger.Manual, Now, Now.AddHours(3), Now));
        Assert.True(SyncSchedule.IsDue(SyncTrigger.Manual, null, null, Now));
    }

    [Fact]
    public void Opening_the_app_syncs_at_most_every_30_minutes()
    {
        Assert.True(SyncSchedule.IsDue(SyncTrigger.AppOpen, null, null, Now));
        Assert.False(SyncSchedule.IsDue(SyncTrigger.AppOpen, Now.AddMinutes(-29), null, Now));
        Assert.True(SyncSchedule.IsDue(SyncTrigger.AppOpen, Now.AddMinutes(-30), null, Now));
        // Relógio do celular que voltou no tempo não trava a sincronização até alcançar a última tentativa.
        Assert.True(SyncSchedule.IsDue(SyncTrigger.AppOpen, Now.AddDays(2), null, Now));
    }

    [Fact]
    public void Finishing_a_workout_syncs_now_but_respects_the_wait_after_failures()
    {
        Assert.True(SyncSchedule.IsDue(SyncTrigger.WorkoutFinished, Now.AddMinutes(-1), null, Now));
        Assert.False(SyncSchedule.IsDue(SyncTrigger.WorkoutFinished, Now.AddMinutes(-1), Now.AddMinutes(5), Now));
        Assert.False(SyncSchedule.IsDue(SyncTrigger.AppOpen, Now.AddHours(-2), Now.AddMinutes(5), Now));
        Assert.True(SyncSchedule.IsDue(SyncTrigger.AppOpen, Now.AddHours(-2), Now.AddMinutes(-1), Now));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 8)]
    [InlineData(9, 256)]
    [InlineData(10, 360)]
    [InlineData(1000, 360)]
    public void Wait_doubles_after_each_failure_up_to_six_hours(int failures, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), SyncSchedule.Backoff(failures));

    [Fact]
    public void Server_retry_after_is_honored_up_to_a_day()
    {
        Assert.Equal(Now.AddMinutes(1), SyncSchedule.RetryAt(1, Now));
        Assert.Equal(Now.AddMinutes(1), SyncSchedule.RetryAt(1, Now, TimeSpan.FromSeconds(20))); // menor que a espera
        Assert.Equal(Now.AddMinutes(45), SyncSchedule.RetryAt(1, Now, TimeSpan.FromMinutes(45)));
        Assert.Equal(Now.AddHours(24), SyncSchedule.RetryAt(1, Now, TimeSpan.FromDays(30)));
    }

    // ---- Mudanças deste aparelho ----

    [Fact]
    public void Detection_compares_with_what_was_agreed_and_with_the_pending_change()
    {
        // Igual ao combinado com a conta.
        Assert.Equal(SyncLocalChange.None, SyncExchangeRules.Detect("a", false, null, "a"));
        Assert.Equal(SyncLocalChange.None, SyncExchangeRules.Detect(null, false, null, null)); // nunca existiu
        // Alterou e voltou ao combinado antes de enviar: a alteração deixa de existir.
        Assert.Equal(SyncLocalChange.Cancel, SyncExchangeRules.Detect("a", true, "b", "a"));
        Assert.Equal(SyncLocalChange.Cancel, SyncExchangeRules.Detect(null, true, "b", null)); // criado e apagado offline
        // A mesma alteração pendente: mantém o carimbo (a hora da edição).
        Assert.Equal(SyncLocalChange.Keep, SyncExchangeRules.Detect("a", true, "b", "b"));
        Assert.Equal(SyncLocalChange.Keep, SyncExchangeRules.Detect("a", true, null, null)); // exclusão pendente
        // Alteração nova.
        Assert.Equal(SyncLocalChange.Stamp, SyncExchangeRules.Detect("a", false, null, "b"));
        Assert.Equal(SyncLocalChange.Stamp, SyncExchangeRules.Detect("a", true, "b", "c"));
        Assert.Equal(SyncLocalChange.Stamp, SyncExchangeRules.Detect("a", false, null, null)); // excluído aqui
        Assert.Equal(SyncLocalChange.Stamp, SyncExchangeRules.Detect(null, false, null, "a")); // criado aqui
    }

    [Fact]
    public void Received_document_wins_by_the_later_change_or_by_the_side_chosen_when_joining()
    {
        var earlier = new SyncClock(1000, 0, "0000000000000001");
        var later = new SyncClock(2000, 0, "0000000000000002");

        foreach (var mode in Enum.GetValues<SyncJoinMode>())
            Assert.True(SyncExchangeRules.RemoteWins(mode, null, earlier)); // sem alteração aqui, o recebido vale

        Assert.True(SyncExchangeRules.RemoteWins(SyncJoinMode.Merge, earlier, later));
        Assert.False(SyncExchangeRules.RemoteWins(SyncJoinMode.Merge, later, earlier));
        Assert.False(SyncExchangeRules.RemoteWins(SyncJoinMode.Merge, later, later)); // empate: fica o daqui

        Assert.True(SyncExchangeRules.RemoteWins(SyncJoinMode.KeepAccount, later, earlier));
        Assert.False(SyncExchangeRules.RemoteWins(SyncJoinMode.KeepDevice, earlier, later));
    }

    // ---- Servidor e envelope ----

    [Theory]
    [InlineData("https://sync.exemplo.com.br/", "https://sync.exemplo.com.br/")]
    [InlineData("https://sync.exemplo.com.br", "https://sync.exemplo.com.br/")]
    [InlineData("  https://sync.exemplo.com.br:8443/ ", "https://sync.exemplo.com.br:8443/")]
    public void Server_address_is_accepted_only_as_an_https_root(string text, string expected) =>
        Assert.Equal(new Uri(expected), SyncOptions.ParseServer(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://sync.exemplo.com.br/")]
    [InlineData("https://sync.exemplo.com.br/api/")]
    [InlineData("https://sync.exemplo.com.br/?a=1")]
    [InlineData("https://sync.exemplo.com.br/#x")]
    [InlineData("https://usuario:senha@sync.exemplo.com.br/")]
    [InlineData("sync.exemplo.com.br")]
    [InlineData("ftp://sync.exemplo.com.br/")]
    public void Anything_else_leaves_sync_unavailable(string? text)
    {
        Assert.Null(SyncOptions.ParseServer(text));
        Assert.False(new SyncOptions { ServerUri = SyncOptions.ParseServer(text) }.IsConfigured);
    }

    [Fact]
    public void Delete_page_lives_on_the_same_server()
    {
        var options = new SyncOptions { ServerUri = SyncOptions.ParseServer("https://sync.exemplo.com.br") };
        Assert.Equal(new Uri("https://sync.exemplo.com.br" + SyncApi.DeletePagePath), options.DeletePageUri);
        Assert.Null(new SyncOptions().DeletePageUri);
    }

    [Fact]
    public void Envelope_from_a_newer_app_is_recognized_without_opening_it()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var sealedDoc = SyncEnvelope.Seal(keys, new SyncEnvelopeContent(SyncDocName.Profile.ToString(),
            new SyncClock(1000, 0, "0123456789abcdef"), "{}"u8.ToArray()));
        Assert.False(SyncEnvelope.IsNewerFormat(sealedDoc.Payload));

        var newer = sealedDoc.Payload.ToArray();
        newer[0] = SyncEnvelope.FormatVersion + 1;
        Assert.True(SyncEnvelope.IsNewerFormat(newer));
        Assert.False(SyncEnvelope.IsNewerFormat([]));
    }

    // ---- Nome do aparelho ----

    [Fact]
    public void Device_name_opens_only_with_the_key_of_the_same_account()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var label = SyncDeviceLabel.Seal(keys, "  samsung   SM-S911B ");
        Assert.Equal("samsung SM-S911B", SyncDeviceLabel.Open(keys, label));

        Assert.Null(SyncDeviceLabel.Open(SyncKeys.Derive(AccountKey.Generate()), label));
        var tampered = label.ToArray();
        tampered[^1] ^= 1;
        Assert.Null(SyncDeviceLabel.Open(keys, tampered));
        Assert.Null(SyncDeviceLabel.Open(keys, null));
        Assert.Null(SyncDeviceLabel.Open(keys, [1, 2, 3]));
        Assert.Null(SyncDeviceLabel.Open(keys, SyncDeviceLabel.Seal(keys, "   "))); // sem nome
    }

    [Fact]
    public void Device_name_is_cut_without_splitting_characters()
    {
        Assert.Equal(SyncDeviceLabel.MaxChars, SyncDeviceLabel.Normalize(new string('a', 100)).Length);

        // Um emoji (par substituto) na posição do corte sai inteiro.
        var text = new string('a', SyncDeviceLabel.MaxChars - 1) + "💪" + "bb";
        var cut = SyncDeviceLabel.Normalize(text);
        Assert.Equal(new string('a', SyncDeviceLabel.MaxChars - 1), cut);

        // Muitos bytes (letras fora do ASCII): o limite em bytes também vale, sem separar pares.
        var wide = SyncDeviceLabel.Normalize(string.Concat(Enumerable.Repeat("💪", 70)));
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(wide) <= 200);
        Assert.Equal(0, wide.Length % 2);
        Assert.True(char.IsHighSurrogate(wide[0]) && char.IsLowSurrogate(wide[^1]));
    }

    // ---- Cofre da chave ----

    private sealed class MemoryStore : ISecureStore
    {
        public ConcurrentDictionary<string, string> Values { get; } = new();

        public Task<string?> GetAsync(string key) => Task.FromResult(Values.TryGetValue(key, out var v) ? v : null);

        public Task SetAsync(string key, string value)
        {
            Values[key] = value;
            return Task.CompletedTask;
        }

        public Task RemoveAsync(string key)
        {
            Values.TryRemove(key, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class Installation(string id) : IAppInstallation
    {
        public string InstallationId { get; set; } = id;
    }

    [Fact]
    public async Task Key_and_token_are_kept_per_link_and_removed_on_request()
    {
        var store = new MemoryStore();
        var secrets = new SyncSecrets(store, new Installation("instalacao-1"));
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        await secrets.SaveAsync(first, new SyncCredentials(FixedKey, "token-1"));
        await secrets.SaveAsync(second, new SyncCredentials(FixedKey, null));
        Assert.Equal("token-1", (await secrets.GetAsync(first))!.Token);
        Assert.Equal(FixedKey.ToString(), (await secrets.GetAsync(first))!.Key.ToString());
        Assert.Null((await secrets.GetAsync(second))!.Token);
        Assert.Null(await secrets.GetAsync(Guid.NewGuid()));

        await secrets.RemoveAsync(first);
        Assert.Null(await secrets.GetAsync(first));
        Assert.NotNull(await secrets.GetAsync(second));

        await secrets.RemoveAllAsync();
        Assert.Null(await secrets.GetAsync(second));
        Assert.DoesNotContain(store.Values.Keys, k => k.StartsWith("gymtrack.sync.link.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Keys_left_by_another_installation_are_wiped()
    {
        // O cofre do iPhone sobrevive à reinstalação do app; o banco, não. As chaves antigas não podem ficar para trás.
        var store = new MemoryStore();
        var installation = new Installation("antiga");
        var link = Guid.NewGuid();
        await new SyncSecrets(store, installation).SaveAsync(link, new SyncCredentials(FixedKey, "token"));

        installation.InstallationId = "nova";
        Assert.Null(await new SyncSecrets(store, installation).GetAsync(link));
        Assert.DoesNotContain(store.Values.Keys, k => k.StartsWith("gymtrack.sync.link.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Damaged_entry_counts_as_missing()
    {
        var store = new MemoryStore();
        var secrets = new SyncSecrets(store, new Installation("instalacao"));
        var link = Guid.NewGuid();
        await secrets.SaveAsync(link, new SyncCredentials(FixedKey, "token"));
        var entry = store.Values.Keys.Single(k => k.StartsWith("gymtrack.sync.link.", StringComparison.Ordinal));

        foreach (var damaged in new[] { "", "2|AAAA|t", "1|não-é-base64|t", "1|AAAA|t", "1|só-duas" })
        {
            store.Values[entry] = damaged;
            Assert.Null(await secrets.GetAsync(link));
        }
    }

    // ---- Sinal de alteração ----

    [Fact]
    public void Change_signal_is_consumed_once_per_profile()
    {
        var profile = Guid.NewGuid();
        var other = Guid.NewGuid();
        Assert.False(SyncChangeMarker.TryConsume(profile));
        SyncChangeMarker.Mark(profile);
        SyncChangeMarker.Mark(profile);
        Assert.False(SyncChangeMarker.TryConsume(other));
        Assert.True(SyncChangeMarker.TryConsume(profile));
        Assert.False(SyncChangeMarker.TryConsume(profile));
    }

    // ---- Textos da tela ----

    [Fact]
    public void Pending_text_counts_what_is_still_missing()
    {
        Assert.Equal("", SyncText.Pending(0, 0, 0));
        Assert.Equal("1 alteração deste aparelho a enviar.", SyncText.Pending(1, 0, 0));
        Assert.Equal("3 alterações deste aparelho a enviar e 1 item recebido não pôde ser aplicado aqui.", SyncText.Pending(3, 0, 1));
        Assert.Equal("2 itens recebidos aguardam outro dado ou uma versão mais nova do app e 2 itens recebidos não puderam ser aplicados aqui.",
            SyncText.Pending(0, 2, 2));
    }

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(1536L, "2 KB")]
    [InlineData(25L * 1024 * 1024, "25 MB")]
    [InlineData(1_300_000L, "1,2 MB")]
    public void Sizes_use_the_brazilian_format(long bytes, string expected) => Assert.Equal(expected, SyncText.Size(bytes));

    [Fact]
    public void Usage_and_progress_texts()
    {
        Assert.Equal("1,2 MB de 25 MB usados, em 1 item.", SyncText.Usage(1_300_000, 25L * 1024 * 1024, 1));
        Assert.Equal("Procurando alterações…", SyncText.Progress(new SyncProgress(SyncStage.Checking, 0, 0)));
        Assert.Equal("Recebendo da conta…", SyncText.Progress(new SyncProgress(SyncStage.Receiving, 0, 0)));
        Assert.Equal("Recebendo da conta (1.500)…", SyncText.Progress(new SyncProgress(SyncStage.Receiving, 1500, 0)));
        Assert.Equal("Enviando 3 de 10…", SyncText.Progress(new SyncProgress(SyncStage.Sending, 3, 10)));
        Assert.Equal("Enviando 10 de 10…", SyncText.Progress(new SyncProgress(SyncStage.Sending, 12, 10)));
        Assert.Equal("Enviando…", SyncText.Progress(new SyncProgress(SyncStage.Sending, 0, 0)));
    }

    [Fact]
    public void Run_summary_says_what_happened()
    {
        Assert.Equal("Tudo em dia.", SyncText.RunSummary(new SyncRunResult { Completed = true }));
        Assert.Equal("Sincronizado: 1 item enviado e 4 itens recebidos.",
            SyncText.RunSummary(new SyncRunResult { Completed = true, Sent = 1, Received = 4 }));
        Assert.Equal("Sincronizado: 1 item recebido.", SyncText.RunSummary(new SyncRunResult { Completed = true, Received = 1 }));
        Assert.Equal(SyncText.Problem(SyncProblem.Offline),
            SyncText.RunSummary(new SyncRunResult { Problem = SyncProblem.Offline }));
        Assert.Equal(SyncText.AccountGone, SyncText.RunSummary(new SyncRunResult { AccountGone = true, Completed = true }));

        var full = SyncText.RunSummary(new SyncRunResult { Completed = true, Sent = 2, QuotaFull = true, TooLarge = 1, Unreadable = 2 });
        Assert.Equal(
            "Sincronizado: 2 itens enviados.\n" + SyncText.QuotaFull + "\n" +
            "1 item é grande demais para a conta e fica só neste aparelho.\n" +
            "2 itens da conta não abriram com a chave e não foram aplicados.", full);
    }

    [Fact]
    public void Every_problem_has_a_text_and_no_text_names_a_platform()
    {
        foreach (var problem in Enum.GetValues<SyncProblem>().Where(p => p != SyncProblem.None))
            Assert.False(string.IsNullOrWhiteSpace(SyncText.Problem(problem)), problem.ToString());
        foreach (var failure in Enum.GetValues<SyncApiFailure>())
            Assert.False(string.IsNullOrWhiteSpace(SyncText.Failure(new SyncApiException(failure))), failure.ToString());

        string[] texts =
        [
            SyncText.Intro, SyncText.WhatSyncs, SyncText.WhatStays, SyncText.Triggers, SyncText.KeyWarning, SyncText.CreateConfirm,
            SyncText.JoinQuestion, SyncText.JoinNote, SyncText.RemoveDeviceExplanation, SyncText.TurnOffConfirm,
            SyncText.DeleteAccountConfirm, SyncText.RestoreNote, SyncText.DeleteProfileNote, SyncText.Privacy, SyncText.QuotaFull
        ];
        foreach (var text in texts)
            Assert.DoesNotMatch("Android|iOS|iPhone|Google|Apple|Health Connect|HealthKit", text);
    }
}
