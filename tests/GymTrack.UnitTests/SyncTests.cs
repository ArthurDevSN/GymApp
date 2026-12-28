using System.Security.Cryptography;
using System.Text;
using GymTrack.Application.Sync;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Sync;

namespace GymTrack.UnitTests;

/// <summary>
/// Sincronização, etapa S1 (docs/sincronizacao.md): relógio, nomes dos documentos, regras de junção, chave da conta,
/// derivação das chaves e envelope cifrado. Os valores fixos foram conferidos com uma implementação independente
/// (Python, hashlib/hmac): mudar qualquer um deles quebra a compatibilidade entre aparelhos.
/// </summary>
public class SyncTests
{
    private const string Node = "0123456789abcdef";
    private static readonly DateTime Now = new(2026, 12, 5, 15, 0, 0, DateTimeKind.Utc);
    private static readonly AccountKey FixedKey = AccountKey.FromSecret(Enumerable.Range(0, 16).Select(i => (byte)i).ToArray());

    // ---- Relógio ----

    [Fact]
    public void Clock_text_round_trips_and_orders_by_time_then_counter_then_node()
    {
        var clock = new SyncClock(0x0193e5a10000, 5, Node);
        Assert.Equal("0193e5a10000-0005-0123456789abcdef", clock.ToString());
        Assert.Equal(clock, SyncClock.Parse(clock.ToString()));

        Assert.True(clock < clock with { Millis = clock.Millis + 1, Counter = 0 });
        Assert.True(clock < clock with { Counter = 6 });
        Assert.True(clock < clock with { Node = "0123456789abcdf0" });
        Assert.Equal(0, clock.CompareTo(SyncClock.Parse("0193e5a10000-0005-0123456789abcdef")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0193e5a10000-0005-0123456789ABCDEF")] // maiúsculas
    [InlineData("193e5a10000-0005-0123456789abcdef")]  // milissegundos curtos
    [InlineData("0193e5a10000-005-0123456789abcdef")]
    [InlineData("0193e5a10000-0005-0123456789abcde")]
    [InlineData("0193e5a10000_0005_0123456789abcdef")]
    [InlineData("0193e5a1000g-0005-0123456789abcdef")]
    public void Clock_parse_refuses_malformed_text(string text) => Assert.False(SyncClock.TryParse(text, out _));

    [Fact]
    public void Hybrid_clock_never_goes_back_even_if_the_phone_clock_does()
    {
        var clock = new HybridLogicalClock(Node);
        var first = clock.Next(Now);
        var second = clock.Next(Now.AddMinutes(-10)); // relógio do celular atrasado
        var third = clock.Next(Now);
        Assert.True(second > first);
        Assert.True(third > second);
        Assert.Equal(first.Millis, third.Millis);
        Assert.Equal(2, third.Counter);
    }

    [Fact]
    public void Hybrid_clock_stamps_after_a_remote_stamp_from_a_clock_ahead()
    {
        var clock = new HybridLogicalClock(Node);
        clock.Next(Now);
        var remote = new SyncClock(new DateTimeOffset(Now.AddHours(2)).ToUnixTimeMilliseconds(), 7, "fedcba9876543210");
        clock.Observe(remote, Now);
        var next = clock.Next(Now);
        Assert.True(next > remote);
        Assert.Equal(remote.Millis, next.Millis);
        Assert.Equal(8, next.Counter);

        // Retomado do último carimbo guardado, continua depois dele.
        var resumed = new HybridLogicalClock(Node, clock.Last);
        Assert.True(resumed.Next(Now) > next);
    }

    [Fact]
    public void Hybrid_clock_moves_to_the_next_millisecond_when_the_counter_runs_out()
    {
        var millis = new DateTimeOffset(Now).ToUnixTimeMilliseconds();
        var clock = new HybridLogicalClock(Node, new SyncClock(millis, SyncClock.MaxCounter, Node));
        var next = clock.Next(Now);
        Assert.Equal(new SyncClock(millis + 1, 0, Node), next);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0123456789ABCDEF")]
    [InlineData("0123")]
    public void Hybrid_clock_refuses_an_invalid_device_id(string node) =>
        Assert.Throws<ArgumentException>(() => new HybridLogicalClock(node));

    [Fact]
    public void New_device_ids_are_valid_and_different()
    {
        var a = SyncClock.NewNode();
        var b = SyncClock.NewNode();
        Assert.True(SyncClock.IsValidNode(a));
        Assert.NotEqual(a, b);
    }

    // ---- Nomes ----

    [Fact]
    public void Document_names_have_stable_text_and_parse_back()
    {
        var id = Guid.Parse("0193e5a1-0000-7000-8000-000000000001");
        var day = new DateOnly(2026, 12, 5);
        var names = new Dictionary<string, SyncDocName>
        {
            ["profile"] = SyncDocName.Profile,
            ["settings"] = SyncDocName.Settings,
            ["session:0193e5a1-0000-7000-8000-000000000001"] = SyncDocName.Of(SyncDocKind.Session, id),
            ["template-version:0193e5a1-0000-7000-8000-000000000001"] = SyncDocName.Of(SyncDocKind.TemplateVersion, id),
            ["exercise-state:lib:supino-reto-barra"] = SyncDocName.State(SyncDocKind.ExerciseState, SyncItemRef.Library("supino-reto-barra")),
            ["food-state:own:0193e5a1-0000-7000-8000-000000000001"] = SyncDocName.State(SyncDocKind.FoodState, SyncItemRef.Own(id)),
            ["body-measurement:ext:2:linha-7"] = SyncDocName.External(SyncDocKind.BodyMeasurement, DataSource.FileImport, "linha-7"),
            ["circumference:day:2026-12-05:1"] = SyncDocName.ManualCircumference(day, CircumferenceSite.Waist),
            ["daily-value:2026-12-05:1:1"] = SyncDocName.DailyValue(day, DailyMetric.Steps, DataSource.Manual),
        };
        foreach (var (text, name) in names)
        {
            Assert.Equal(text, name.ToString());
            Assert.True(SyncDocName.TryParse(text, out var parsed));
            Assert.Equal(name, parsed);
        }
        Assert.True(SyncDocName.Of(SyncDocKind.Water, id).TryGetId(out var back));
        Assert.Equal(id, back);
        Assert.False(names["circumference:day:2026-12-05:1"].TryGetId(out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("photo:0193e5a1-0000-7000-8000-000000000001")] // fotos não sincronizam
    [InlineData("profile:x")]                                  // documento único não tem chave
    [InlineData("session")]
    [InlineData("Session:0193e5a1-0000-7000-8000-000000000001")]
    public void Unknown_or_malformed_names_are_refused(string? text) => Assert.False(SyncDocName.TryParse(text, out _));

    [Fact]
    public void Kinds_have_unique_keys_and_dependencies_come_first()
    {
        Assert.Equal(Enum.GetValues<SyncDocKind>().Length, SyncDocKinds.All.Select(SyncDocKinds.Key).Distinct().Count());
        int Order(SyncDocKind k) => SyncDocKinds.All.ToList().IndexOf(k);
        Assert.True(Order(SyncDocKind.Exercise) < Order(SyncDocKind.ExerciseState));
        Assert.True(Order(SyncDocKind.Program) < Order(SyncDocKind.Template));
        Assert.True(Order(SyncDocKind.Template) < Order(SyncDocKind.TemplateVersion));
        Assert.True(Order(SyncDocKind.TemplateVersion) < Order(SyncDocKind.Session));
        Assert.True(Order(SyncDocKind.Program) < Order(SyncDocKind.Cycle));
        Assert.True(Order(SyncDocKind.Food) < Order(SyncDocKind.FoodEntry));
        Assert.True(Order(SyncDocKind.Food) < Order(SyncDocKind.FavoriteMeal));
    }

    [Fact]
    public void Item_refs_point_to_the_library_by_key_and_to_own_items_by_id()
    {
        var id = Guid.CreateVersion7();
        Assert.True(SyncItemRef.IsLibrary(SyncItemRef.Library("agachamento-livre"), out var key));
        Assert.Equal("agachamento-livre", key);
        Assert.True(SyncItemRef.IsOwn(SyncItemRef.Own(id), out var own));
        Assert.Equal(id, own);
        Assert.False(SyncItemRef.IsLibrary("lib:", out _));
        Assert.False(SyncItemRef.IsOwn("own:nao-e-id", out _));
        Assert.False(SyncItemRef.IsOwn(SyncItemRef.Library("x"), out _));
    }

    // ---- Regras de junção ----

    [Fact]
    public void Remote_wins_only_with_a_later_stamp()
    {
        var local = new SyncClock(1000, 0, Node);
        Assert.True(SyncConflict.RemoteWins(null, local));
        Assert.True(SyncConflict.RemoteWins(local, local with { Counter = 1 }));
        Assert.False(SyncConflict.RemoteWins(local, local));
        Assert.False(SyncConflict.RemoteWins(local, local with { Millis = 999 }));
    }

    [Fact]
    public void Repeated_version_number_stays_with_the_version_created_first()
    {
        Guid v1 = Guid.CreateVersion7(), older = Guid.CreateVersion7(), newer = Guid.CreateVersion7();
        var local = new[] { new TemplateVersionSlot(v1, 1, Now.AddDays(-9)), new TemplateVersionSlot(older, 2, Now.AddDays(-1)) };

        // A recebida foi criada depois: ela passa para o número seguinte ao maior.
        var result = TemplateVersionNumbering.Merge(local, new TemplateVersionSlot(newer, 2, Now));
        Assert.Equal(new Dictionary<Guid, int> { [newer] = 3 }, result);

        // A recebida foi criada antes: fica com o número, e a local cede.
        result = TemplateVersionNumbering.Merge(local, new TemplateVersionSlot(newer, 2, Now.AddDays(-2)));
        Assert.Equal(new Dictionary<Guid, int> { [newer] = 2, [older] = 3 }, result);

        // Sem colisão, nada muda.
        result = TemplateVersionNumbering.Merge(local, new TemplateVersionSlot(newer, 3, Now));
        Assert.Equal(new Dictionary<Guid, int> { [newer] = 3 }, result);
    }

    [Fact]
    public void Same_creation_time_breaks_the_tie_by_id()
    {
        var small = Guid.Parse("00000000-0000-7000-8000-000000000001");
        var large = Guid.Parse("00000000-0000-7000-8000-000000000002");
        Assert.True(TemplateVersionNumbering.Precedes(new(small, 2, Now), new(large, 2, Now)));
        Assert.False(TemplateVersionNumbering.Precedes(new(large, 2, Now), new(small, 2, Now)));
    }

    [Fact]
    public void Both_devices_reach_the_same_version_numbers()
    {
        Guid v1 = Guid.CreateVersion7(), a = Guid.CreateVersion7(), b = Guid.CreateVersion7();
        var shared = new TemplateVersionSlot(v1, 1, Now.AddDays(-9));
        var fromA = new TemplateVersionSlot(a, 2, Now.AddHours(-2)); // editada offline no aparelho A
        var fromB = new TemplateVersionSlot(b, 2, Now.AddHours(-1)); // e no aparelho B, depois
        var deviceA = new Dictionary<Guid, TemplateVersionSlot> { [v1] = shared, [a] = fromA };
        var deviceB = new Dictionary<Guid, TemplateVersionSlot> { [v1] = shared, [b] = fromB };

        static void Receive(Dictionary<Guid, TemplateVersionSlot> device, TemplateVersionSlot incoming)
        {
            var numbers = TemplateVersionNumbering.Merge(device.Values.ToList(), incoming);
            device[incoming.Id] = incoming;
            foreach (var (id, number) in numbers) device[id] = device[id] with { Number = number };
        }

        Receive(deviceA, fromB);
        Receive(deviceB, fromA);
        // Cada aparelho publica de novo o que renumerou; o outro recebe e aplica.
        Receive(deviceA, deviceB[b]);
        Receive(deviceB, deviceA[b]);

        Assert.Equal(deviceA.ToDictionary(p => p.Key, p => p.Value.Number), deviceB.ToDictionary(p => p.Key, p => p.Value.Number));
        Assert.Equal(new[] { 1, 2, 3 }, deviceA.Values.Select(v => v.Number).Order());
        Assert.Equal(2, deviceA[a].Number);
        Assert.Equal(3, deviceA[b].Number);
    }

    [Fact]
    public void Active_program_conflict_keeps_the_latest_update_then_the_larger_id()
    {
        Guid small = Guid.Parse("00000000-0000-7000-8000-000000000001"), large = Guid.Parse("00000000-0000-7000-8000-000000000002");
        Assert.True(ActiveProgramRule.FirstStaysActive(small, Now, large, Now.AddMinutes(-1)));
        Assert.False(ActiveProgramRule.FirstStaysActive(small, Now.AddMinutes(-1), large, Now));
        Assert.False(ActiveProgramRule.FirstStaysActive(small, Now, large, Now));
        Assert.True(ActiveProgramRule.FirstStaysActive(large, Now, small, Now));
    }

    [Fact]
    public void Scope_leaves_samples_unfinished_workouts_and_health_platform_data_on_the_device()
    {
        Assert.False(SyncScope.Includes(new Profile { IsSample = true }));
        Assert.True(SyncScope.Includes(new WorkoutSession { Status = SessionStatus.Completed }));
        Assert.False(SyncScope.Includes(new WorkoutSession { Status = SessionStatus.InProgress }));
        Assert.False(SyncScope.Includes(new WorkoutSession { Status = SessionStatus.Paused }));
        Assert.False(SyncScope.Includes(new WorkoutSession { Status = SessionStatus.Completed, IsSample = true }));
        Assert.False(SyncScope.Includes(new TrainingProgram { IsSample = true }));
        Assert.True(SyncScope.Includes(new BodyMeasurement { Source = DataSource.Manual, WeightKg = 80 }));
        Assert.True(SyncScope.Includes(new BodyMeasurement { Source = DataSource.FileImport, WeightKg = 80 }));
        Assert.False(SyncScope.Includes(new BodyMeasurement { Source = DataSource.HealthConnect, WeightKg = 80 }));
        Assert.False(SyncScope.Includes(new DailyHealthValue { Source = DataSource.HealthKit }));
        Assert.False(SyncScope.Includes(new ActivitySession { Source = DataSource.SamsungHealth }));
        Assert.False(SyncScope.Includes(new WaterEntry { IsSample = true }));

        // A imagem escolhida é do aparelho: sozinha, a camada pessoal não sobe.
        Assert.False(SyncScope.HasSyncedData(new ProfileExerciseState { PreferredMediaId = Guid.CreateVersion7() }));
        Assert.True(SyncScope.HasSyncedData(new ProfileExerciseState { Notes = "pegada fechada" }));
        Assert.False(SyncScope.HasSyncedData(new ProfileFoodState()));
        Assert.True(SyncScope.HasSyncedData(new ProfileFoodState { IsFavorite = true }));
    }

    // ---- Chave da conta ----

    [Fact]
    public void Account_key_text_is_fixed_for_the_same_bytes()
    {
        Assert.Equal("000G-40R4-0M30-E209-185G-R38E-1XNZ", FixedKey.ToString());
        Assert.Equal(Enumerable.Range(0, 16).Select(i => (byte)i), FixedKey.ToSecret());
    }

    [Fact]
    public void Generated_keys_round_trip_through_the_text()
    {
        for (var i = 0; i < 50; i++)
        {
            var key = AccountKey.Generate();
            var text = key.ToString();
            Assert.Equal(AccountKey.CharCount + AccountKey.CharCount / AccountKey.GroupSize - 1, text.Length);
            Assert.True(AccountKey.TryParse(text, out var back, out var error));
            Assert.Equal(AccountKeyError.None, error);
            Assert.Equal(key, back);
        }
    }

    [Theory]
    [InlineData("000g-40r4-0m30-e209-185g-r38e-1xnz")]  // minúsculas
    [InlineData("000G40R40M30E209185GR38E1XNZ")]         // sem traços
    [InlineData(" 000G 40R4 0M30 E209 185G R38E 1XNZ ")] // espaços
    [InlineData("OOOG-4OR4-OM3O-E2O9-l85G-R38E-IXNZ")]   // O no lugar de 0, l e I no lugar de 1
    [InlineData("000G–40R4—0M30-E209-185G-R38E-1XNZ")]   // travessões
    public void Reading_the_key_forgives_case_spacing_and_lookalike_characters(string text)
    {
        Assert.True(AccountKey.TryParse(text, out var key, out _));
        Assert.Equal(FixedKey, key);
    }

    [Theory]
    [InlineData("", AccountKeyError.Empty)]
    [InlineData(" - ", AccountKeyError.Empty)]
    [InlineData("000G-40R4-0M30", AccountKeyError.Length)]
    [InlineData("000G-40R4-0M30-E209-185G-R38E-1XNZ0", AccountKeyError.Length)]
    [InlineData("000G-40R4-0M30-E209-185G-R38E-1XNU", AccountKeyError.InvalidCharacter)] // U não faz parte do alfabeto
    [InlineData("100G-40R4-0M30-E209-185G-R38E-1XNZ", AccountKeyError.Checksum)]        // um caractere trocado
    [InlineData("000G-40R4-0M30-E209-185G-R38E-1XZN", AccountKeyError.Checksum)]        // dois caracteres invertidos
    public void Typing_mistakes_are_reported_without_accepting_another_key(string text, AccountKeyError expected)
    {
        Assert.False(AccountKey.TryParse(text, out var key, out var error));
        Assert.Null(key);
        Assert.Equal(expected, error);
        Assert.NotEmpty(SyncText.KeyError(error));
    }

    [Fact]
    public void Every_issue_has_a_message()
    {
        foreach (var issue in Enum.GetValues<SyncIssue>()) Assert.NotEmpty(SyncText.Issue(issue));
        Assert.Empty(SyncText.KeyError(AccountKeyError.None));
    }

    // ---- Derivação das chaves ----

    [Fact]
    public void Hkdf_matches_rfc_5869_test_case_1()
    {
        var okm = HKDF.DeriveKey(HashAlgorithmName.SHA256, Enumerable.Repeat((byte)0x0b, 22).ToArray(), 42,
            Enumerable.Range(0, 13).Select(i => (byte)i).ToArray(), Enumerable.Range(0xf0, 10).Select(i => (byte)i).ToArray());
        Assert.Equal("3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865", Convert.ToHexStringLower(okm));
    }

    [Fact]
    public void Derived_values_are_fixed_for_the_same_key()
    {
        var keys = SyncKeys.Derive(FixedKey);
        Assert.Equal("031340c45d414b0b15b1d212ff7182cd", keys.AccountId);
        Assert.Equal("EwJgwJcGeG87_X9mD2tR298tiZnySJm3h7_jZ4AjurE", keys.AuthSecret);
        Assert.Equal("f9XDTeOp9zYirY-PxYPX-g", keys.DocIdFor("session:0193e5a1-0000-7000-8000-000000000001"));
        Assert.Equal("pmaSd-4mqcqLg0aYWJL29w", keys.DocIdFor("profile"));
    }

    [Fact]
    public void Different_accounts_get_unrelated_ids_and_keys()
    {
        var a = SyncKeys.Derive(AccountKey.Generate());
        var b = SyncKeys.Derive(AccountKey.Generate());
        Assert.NotEqual(a.AccountId, b.AccountId);
        Assert.NotEqual(a.AuthSecret, b.AuthSecret);
        Assert.NotEqual(a.DocIdFor("profile"), b.DocIdFor("profile"));
        Assert.NotEqual(a.DocIdFor("profile"), a.DocIdFor("settings"));
        Assert.Equal(22, a.DocIdFor("profile").Length);
        Assert.DoesNotContain(a.AccountId, a.AuthSecret);
    }

    // ---- Envelope ----

    private static SyncEnvelopeContent Content(string name = "session:0193e5a1-0000-7000-8000-000000000001", string? json = "{\"name\":\"Treino A\",\"totalSets\":18}") =>
        new(name, new SyncClock(0x0193e5a10000, 3, Node), json is null ? null : Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Sealed_document_opens_with_the_same_content()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var content = Content();
        var sealedDoc = SyncEnvelope.Seal(keys, content);
        Assert.Equal(keys.DocIdFor(content.Name), sealedDoc.DocId);
        Assert.Equal(SyncEnvelope.FormatVersion, sealedDoc.Payload[0]);

        var opened = SyncEnvelope.Open(keys, sealedDoc.DocId, sealedDoc.Payload);
        Assert.Equal(content.Name, opened.Name);
        Assert.Equal(content.Clock, opened.Clock);
        Assert.Equal(content.Data, opened.Data);
        Assert.False(opened.Deleted);
    }

    [Fact]
    public void Deletion_travels_without_data()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var sealedDoc = SyncEnvelope.Seal(keys, Content(json: null));
        var opened = SyncEnvelope.Open(keys, sealedDoc.DocId, sealedDoc.Payload);
        Assert.True(opened.Deleted);
        Assert.Null(opened.Data);
    }

    [Fact]
    public void Server_sees_neither_the_name_nor_the_content()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var content = Content(json: "{\"exerciseName\":\"Supino reto com barra\",\"weightKg\":82.5}");
        var payload = SyncEnvelope.Seal(keys, content).Payload;
        Assert.True(payload.AsSpan().IndexOf(Encoding.UTF8.GetBytes("session")) < 0);
        Assert.True(payload.AsSpan().IndexOf(Encoding.UTF8.GetBytes("Supino")) < 0);
        // Nonce aleatório: o mesmo conteúdo cifrado duas vezes não se repete.
        Assert.NotEqual(payload, SyncEnvelope.Seal(keys, content).Payload);
    }

    [Fact]
    public void Altered_document_is_refused()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var sealedDoc = SyncEnvelope.Seal(keys, Content());
        for (var i = 1; i < sealedDoc.Payload.Length; i += Math.Max(1, sealedDoc.Payload.Length / 7))
        {
            var altered = sealedDoc.Payload.ToArray();
            altered[i] ^= 0x01;
            Assert.Throws<SyncEnvelopeException>(() => SyncEnvelope.Open(keys, sealedDoc.DocId, altered));
        }
    }

    [Fact]
    public void Document_from_another_account_or_in_another_place_is_refused()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var other = SyncKeys.Derive(AccountKey.Generate());
        var first = SyncEnvelope.Seal(keys, Content("profile", "{\"name\":\"Ana\"}"));
        var second = SyncEnvelope.Seal(keys, Content("settings", "{\"weightUnit\":1}"));

        Assert.Throws<SyncEnvelopeException>(() => SyncEnvelope.Open(other, first.DocId, first.Payload));
        // O servidor não consegue trocar documentos de lugar: o identificador entra na autenticação.
        Assert.Throws<SyncEnvelopeException>(() => SyncEnvelope.Open(keys, second.DocId, first.Payload));
    }

    [Fact]
    public void Unknown_format_and_bad_sizes_are_refused()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var sealedDoc = SyncEnvelope.Seal(keys, Content());
        var future = sealedDoc.Payload.ToArray();
        future[0] = 2;
        Assert.Contains("atualize", Assert.Throws<SyncEnvelopeException>(() => SyncEnvelope.Open(keys, sealedDoc.DocId, future)).Message);
        Assert.Throws<SyncEnvelopeException>(() => SyncEnvelope.Open(keys, sealedDoc.DocId, sealedDoc.Payload.AsSpan(0, 20)));
        Assert.Throws<SyncEnvelopeException>(() => SyncEnvelope.Open(keys, sealedDoc.DocId, new byte[SyncEnvelope.MaxPayloadBytes + 1]));
        Assert.Throws<SyncEnvelopeException>(() => SyncEnvelope.Seal(keys, Content(name: "")));
        Assert.Throws<SyncEnvelopeException>(() =>
            SyncEnvelope.Seal(keys, Content() with { Data = new byte[SyncEnvelope.MaxDataBytes + 1] }));
    }

    [Fact]
    public void Large_repetitive_documents_are_compressed_before_sealing()
    {
        var keys = SyncKeys.Derive(FixedKey);
        var json = "[" + string.Join(",", Enumerable.Repeat("{\"setNumber\":1,\"reps\":10,\"weightKg\":82.5,\"isCompleted\":true}", 2000)) + "]";
        var sealedDoc = SyncEnvelope.Seal(keys, Content(json: json));
        Assert.True(sealedDoc.Payload.Length < json.Length / 10);
        Assert.Equal(json, Encoding.UTF8.GetString(SyncEnvelope.Open(keys, sealedDoc.DocId, sealedDoc.Payload).Data!));
    }

    [Fact]
    public void Envelope_cipher_is_available_where_the_tests_run() => Assert.True(SyncEnvelope.IsSupported);
}
