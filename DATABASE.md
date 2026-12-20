# Banco de dados do GymTrack

SQLite local, acessado com **Entity Framework Core 10** (`Microsoft.EntityFrameworkCore.Sqlite`).
Modelo em `src/GymTrack.Infrastructure/Persistence/GymTrackDbContext.cs`; migrações em `Persistence/Migrations/`.

## Arquivos no aparelho

Pasta de dados: Android — `FileSystem.AppDataDirectory`; iOS — `Library/GymTrack` (dentro de `FileSystem.AppDataDirectory`).

| Item | Caminho relativo à pasta de dados |
|---|---|
| Banco | `gymtrack.db3` (+ `-wal`/`-shm` do modo WAL) |
| Imagens | `media/bundled/` (empacotadas, recopiadas a cada versão) e `media/user/` (importadas pelo usuário e fotos de perfil) |
| Backups internos | `backups/` (segurança antes de restaurar) e `backups/pre-migration/` (antes de migrar; mantém os 3 últimos) |
| Atualização que falhou | `gymtrack.db3.atualizacao-falhou` (marca; enquanto existir, o banco não é aberto) e `gymtrack.db3.<data>.falhou` (banco que falhou, guardado ao restaurar a cópia; mantém os 2 últimos) |

A pasta é privada do app e fica fora dos backups automáticos do sistema (Android: `allowBackup=false`; iOS: pasta marcada
para não ir ao iCloud): nada sai do aparelho sem uma exportação feita pelo usuário. Exportações salvas no aparelho vão para
`Downloads/GymTrack` (Android) ou para a pasta Documentos do app, visível em Arquivos › No meu iPhone › GymTrack (iOS).

## Convenções

- **Chaves**: `Guid` v7 (ordenado por tempo) em todas as entidades, exceto `MuscleGroups` (int fixo, semeado) e `UserSettings` (linha única, `Id = 1`).
- **Perfis**: toda tabela pessoal tem `ProfileId` (FK `RESTRICT` para `Profiles`), inclusive as filhas; o `DbContext` aplica filtro
  global pelo perfil ativo, preenche o `ProfileId` das inclusões e recusa gravar em linha de outro perfil ou sem perfil ativo
  (veja "Perfis locais" em ARCHITECTURE.md). Exercícios personalizados e imagens importadas têm `OwnerProfileId`; a biblioteca
  padrão fica com `OwnerProfileId = NULL` e é compartilhada.
- **`decimal` → `REAL`** (conversão global): o SQLite não ordena nem agrega `decimal` gravado como texto.
- **`DateTime` sempre em UTC** (`UtcDateTimeConverter`); datas de calendário usam `DateOnly` (`SessionDate`, `MeasuredOn`, `StartDate`, `EndDate`).
- **Enums como inteiros** com valores explícitos (seguro para mudanças de ordem). Ver `src/GymTrack.Domain/Enums/Enums.cs`.
- `PRAGMA foreign_keys=ON` (string de conexão) e `PRAGMA journal_mode=WAL` (inicialização).
- Campos de texto têm tamanho máximo (validação também na camada de aplicação).

## Diagrama

```mermaid
erDiagram
    Profiles ||--|| ProfileSettings : ""
    Profiles ||--o{ ProfileExerciseStates : ""
    Exercises ||--o{ ProfileExerciseStates : ""
    Profiles ||--o{ TrainingPrograms : "ProfileId"
    Profiles ||--o{ WorkoutSessions : "ProfileId"
    Profiles |o--o{ Exercises : "personalizados (OwnerProfileId)"
    MuscleGroups ||--o{ Exercises : "grupo principal"
    Exercises ||--o{ ExerciseSecondaryMuscles : ""
    MuscleGroups ||--o{ ExerciseSecondaryMuscles : ""
    Exercises ||--o{ ExerciseMedia : ""
    TrainingPrograms ||--o{ WorkoutTemplates : ""
    WorkoutTemplates ||--o{ WorkoutTemplateVersions : ""
    WorkoutTemplateVersions ||--o{ WorkoutTemplateExercises : ""
    Exercises ||--o{ WorkoutTemplateExercises : ""
    TrainingPrograms |o--o{ WorkoutSessions : "origem (SET NULL)"
    WorkoutTemplates |o--o{ WorkoutSessions : "origem (SET NULL)"
    WorkoutTemplateVersions |o--o{ WorkoutSessions : "origem (SET NULL)"
    WorkoutSessions ||--o{ WorkoutSessionExercises : ""
    Exercises ||--o{ WorkoutSessionExercises : "RESTRICT"
    WorkoutSessionExercises ||--o{ WorkoutSessionSets : ""
    Exercises ||--o{ PersonalRecords : ""
    WorkoutSessions ||--o{ PersonalRecords : ""
    Profiles ||--o{ BodyMeasurements : "ProfileId"
```

## Tabelas

### Perfis

**`Profiles`** — perfis locais.
`Id`, `Name` (40), `PhotoPath` (400, em `media/user/`), `BirthDate`, `BiologicalSex` (0 não informado, 1 feminino, 2 masculino),
`HeightCm` (`CK_Profiles_Height`: 50–260), `Goal` (0 não informado, 1 perder gordura, 2 manter, 3 ganhar massa, 4 desempenho, 5 saúde),
`PinHash`, `RecoveryCodeHash` (200; PBKDF2-SHA256 com sal, nunca o PIN), `IsSample`, `CreatedAt`, `UpdatedAt`, `LastUsedAt`.

**`ProfileSettings`** — preferências de cada perfil (uma linha por perfil, `ProfileId` único): tema, unidade (kg/lb), descanso padrão,
comportamento do cronômetro, som, vibração, notificações, feedback tátil, tela ligada, RPE/RIR, incremento de carga, primeiro dia da semana.
Um perfil novo copia as preferências do perfil em uso.

**`ProfileExerciseStates`** — camada pessoal do catálogo compartilhado: `ProfileId`, `ExerciseId` (FK, cascade; único por perfil),
`IsFavorite`, `Notes` (2000), `DefaultRestSeconds` (`CK_ProfileExerciseStates_DefaultRest`: 0–1800 s), `IsArchived`,
`PreferredMediaId` (FK para `ExerciseMedia`, `SET NULL`: a imagem escolhida pelo perfil), `UpdatedAt`. Sem linha = estado padrão.

### Planejamento

**`TrainingPrograms`** — programa de treinamento.
`Id`, `Name` (100), `Description` (1000), `Goal`, `StartDate`, `EndDate`, `Notes` (2000), `Status` (1 ativo, 2 inativo, 3 arquivado),
`IsSample`, `ProfileId`, `CreatedAt`, `UpdatedAt`, `ArchivedAt`.
- `UX_TrainingPrograms_SingleActive`: índice único **filtrado** em (`ProfileId`, `Status`) onde `Status = 1` → o próprio banco impede
  dois programas ativos no mesmo perfil.
- `CK_TrainingPrograms_Dates`: `EndDate >= StartDate` quando ambas existem.
- Ativar um programa é uma transação: desativa o atual e ativa o novo.

**`WorkoutTemplates`** — ficha (ex.: "Treino A — Peito e tríceps").
`Id`, `ProgramId` (FK, cascade), `Name`, `Notes`, `SortOrder`, `ScheduledDays` (flags de dias da semana), `LineageId`, `IsArchived`, `CreatedAt`, `UpdatedAt`.
- `LineageId` identifica "a mesma ficha" entre programas duplicados (comparação de sessões entre programas).
- Índices: (`ProgramId`, `SortOrder`), `LineageId`.

**`WorkoutTemplateVersions`** — versões imutáveis da estrutura da ficha.
`Id`, `TemplateId` (FK, cascade), `VersionNumber`, `ChangeNote` (300), `CreatedAt`. Único: (`TemplateId`, `VersionNumber`).
A versão atual é a de maior número.

**`WorkoutTemplateExercises`** — exercícios planejados de uma versão.
`Id`, `TemplateVersionId` (FK, cascade), `ExerciseId` (FK, **restrict**), `SortOrder`, `PlannedSets`, `WarmupSets`, `RepsMin`, `RepsMax`,
`DurationSeconds`, `SuggestedWeightKg`, `RestSeconds`, `Notes` (500).
- `CK_TemplateExercises_Sets`: 1–20 séries e 0–10 aquecimentos. `CK_TemplateExercises_Reps`: `RepsMin <= RepsMax`. `CK_TemplateExercises_Rest`: 0–1800 s.
- Índice: (`TemplateVersionId`, `SortOrder`).

### Biblioteca

**`MuscleGroups`** — 14 grupos fixos semeados pela migração (`chest`, `back`, `biceps`, `triceps`, `shoulders`, `traps`, `quadriceps`,
`hamstrings`, `glutes`, `calves`, `abs`, `forearms`, `fullbody`, `cardio`). `Code` único.

**`Exercises`** — `Id`, `Name` (100), `NameEn`, `SeedKey` (80, chave estável da biblioteca padrão; `NULL` em personalizados),
`PrimaryMuscleGroupId` (FK, restrict), `Equipment`, `Type` (carga×reps, peso corporal, peso corporal + carga, assistido, duração, cardio),
`IsUnilateral`, `Description` (2000), `Instructions` (4000), `DefaultRestSeconds`, `IsCustom`, `OwnerProfileId` (dono do personalizado;
`NULL` na biblioteca), `CreatedAt`, `UpdatedAt`.
- Colunas **mantidas sem uso** desde os perfis: `IsFavorite`, `Notes`, `DefaultRestSeconds` e `IsArchived` (copiadas para
  `ProfileExerciseStates` pela migração; ficam no banco até uma migração de limpeza aprovada à parte).
- Índices: `SeedKey` único filtrado (`IS NOT NULL`), `Name`, (`PrimaryMuscleGroupId`, `IsArchived`), `OwnerProfileId`.
- `CK_Exercises_DefaultRest`: 0–1800 s.
- Exercícios usados em fichas ou sessões são **arquivados** (no perfil), nunca apagados.

**`ExerciseSecondaryMuscles`** — chave composta (`ExerciseId`, `MuscleGroupId`).

**`ExerciseMedia`** — `Id`, `ExerciseId` (FK, cascade), `MediaType` (imagem, GIF, vídeo), `Source` (placeholder, empacotada, importada),
`Path` (400, relativo à pasta de mídia), `IsPrimary` (imagem padrão, compartilhada), `OwnerProfileId` (dono da imagem importada),
`License`, `Attribution`, `SourceUrl`, `CreatedAt`. A imagem que cada perfil escolhe fica em `ProfileExerciseStates.PreferredMediaId`.

### Execução e histórico

**`WorkoutSessions`** — cada treino realizado.
`Id`, `ProgramId`/`TemplateId`/`TemplateVersionId` (FKs opcionais, **SET NULL**), `TemplateLineageId`,
snapshot: `ProgramName`, `Name`, `TemplateVersionNumber`;
tempo: `SessionDate` (data local), `StartedAt`, `EndedAt`, `PausedAt`, `PausedSeconds`, `DurationSeconds`;
`Status` (1 em andamento, 2 pausada, 3 concluída), `Notes`, totais `TotalVolumeKg`/`TotalSets`/`TotalReps`, `IsSample`, `CreatedAt`, `UpdatedAt`.
- `CK_WorkoutSessions_Totals` (totais ≥ 0) e `CK_WorkoutSessions_Status`.
- Índices: (`ProfileId`, `Status`, `StartedAt`), (`ProfileId`, `SessionDate`), `TemplateLineageId`, `IsSample`.

**`WorkoutSessionExercises`** — snapshot do exercício e do planejamento no momento do treino.
`Id`, `SessionId` (FK, cascade), `ExerciseId` (FK, restrict), `TemplateExerciseId`, `SortOrder`,
`ExerciseName`, `ExerciseNameEn`, `MuscleGroupId`, `Equipment`, `ExerciseType`, `IsUnilateral`, `ImagePath`,
`PlannedSets`, `WarmupSets`, `RepsMin`, `RepsMax`, `PlannedDurationSeconds`, `SuggestedWeightKg`, `RestSeconds`, `PlannedNotes`, `Notes`.
- Índices: (`SessionId`, `SortOrder`), `ExerciseId` (busca do "último treino" deste exercício em **todos** os programas, inclusive arquivados).

**`WorkoutSessionSets`** — cada série registrada individualmente.
`Id`, `SessionExerciseId` (FK, cascade), `SetNumber`, `SetType` (aquecimento, preparatória, trabalho, drop set, back-off, até a falha),
`TargetReps`, `TargetWeightKg`, `Reps`, `WeightKg`, `DurationSeconds`, `DistanceMeters`, `Rpe` (1–10), `Rir` (0–10), `IsCompleted`, `CompletedAt`, `Notes`.
- `CK_WorkoutSessionSets_Values`: valores não negativos e faixas de RPE/RIR.
- Índice: (`SessionExerciseId`, `SetNumber`).

**`PersonalRecords`** — marcas atuais por exercício e tipo (dado **derivado**, recalculado a partir das séries).
`Id`, `ExerciseId` (FK, cascade), `RecordType` (maior carga, mais repetições na carga, maior volume na sessão, maior 1RM estimado,
mais repetições, maior duração, maior distância), `Value`, `WeightKg`, `Reps`, `PreviousValue`, `SessionId` (FK, cascade), `SetId`, `SessionDate`, `AchievedAt`.
- Índices: (`ProfileId`, `ExerciseId`, `RecordType`), (`ProfileId`, `SessionDate`), `ExerciseId`.

As 8 tabelas de planejamento e histórico (`TrainingPrograms`, `WorkoutTemplates`, `WorkoutTemplateVersions`, `WorkoutTemplateExercises`,
`WorkoutSessions`, `WorkoutSessionExercises`, `WorkoutSessionSets`, `PersonalRecords`) têm `ProfileId`.
As cargas são sempre gravadas em **kg**; a conversão para lb acontece apenas na exibição/entrada.

### Corpo

**`BodyMeasurements`** — histórico de peso e gordura corporal de cada perfil (uma linha por medição).
`Id`, `ProfileId`, `MeasuredAt` (UTC), `MeasuredOn` (dia local da medição), `WeightKg` (sempre em kg), `BodyFatPercent`,
`Source` (1 manual, 2 arquivo, 3 Health Connect, 4 HealthKit, 5 reservado para o Samsung Health), `ExternalId` (200, identificador
do registro na origem), `Origin` (120, nome legível da origem), `IsSample`, `CreatedAt`, `UpdatedAt`.
- `CK_BodyMeasurements_HasValue` (peso ou gordura), `CK_BodyMeasurements_Weight` (> 0 e ≤ 1000 kg), `CK_BodyMeasurements_BodyFat`
  (0–100%) e `CK_BodyMeasurements_Source`. A aplicação é mais estrita: peso de 20 a 400 kg (45 a 880 lb, conferido na unidade
  digitada), gordura de 2% a 75%, sem data no futuro.
- Índices: (`ProfileId`, `MeasuredOn`), `IsSample` e o único **filtrado** `IX_BodyMeasurements_ProfileId_Source_ExternalId`
  (`ExternalId IS NOT NULL`): o mesmo registro de uma origem entra uma vez só por perfil, então reimportar não duplica.
- Registros manuais têm `ExternalId` e `Origin` nulos e podem ser corrigidos; os importados (próximas etapas) só podem ser excluídos.
- Uma coluna por métrica (em vez de linhas "tipo + valor"): o registro manual guarda peso e gordura juntos e a correção não precisa
  manter pares de linhas; uma importação que traz cada métrica num registro próprio grava uma linha por registro.
- O gráfico e os resumos usam o **último registro de cada dia** (`BodyMetrics.DailyLast`); a lista mostra todos.

### Aparelho

**`UserSettings`** — linha única do aparelho (`DeviceSettings` no código): `LibraryVersion`, `LastBackupAt`, `ActiveProfileId`
(último perfil usado), `AskProfileOnStart`, `ShowProfilesIntro` (aviso único "Agora o GymTrack tem perfis"), `UpdatedAt`.
As colunas de preferências de antes dos perfis (tema, unidade, descanso etc.) foram copiadas para `ProfileSettings` pela migração
e continuam no banco, sem uso, até uma migração de limpeza aprovada à parte.

## Integridade do histórico

1. Sessões guardam um **snapshot** completo (nomes, versão, imagem, planejamento); a exibição do histórico não depende do estado atual de fichas ou exercícios.
2. Editar uma ficha já usada cria uma **nova versão** (`TemplateVersioningPolicy`); versões antigas não mudam.
3. Exercícios e fichas referenciados são **arquivados** (exclusão lógica).
4. Excluir um programa definitivamente (dupla confirmação) mantém as sessões: as FKs de origem viram `NULL` e o snapshot preserva os nomes.
5. `ExerciseId` das sessões usa `RESTRICT`: o banco recusa apagar um exercício com histórico.
6. Operações com várias entidades usam **transação** explícita: ativar programa, finalizar sessão + recordes, corrigir/excluir sessões,
   dados de exemplo e restauração de backup.

## Migrações e atualizações

- Na inicialização (`DatabaseInitializer`): ativa WAL, verifica migrações pendentes e, se já existe banco, faz uma cópia consistente
  com `VACUUM INTO` em `backups/pre-migration/` **antes** de aplicar `MigrateAsync`. Depois de migrar, confere as chaves estrangeiras
  (`foreign_key_check`), a integridade (`integrity_check`) e se cada tabela que já existia tem as mesmas linhas (a única linha que
  uma migração pode acrescentar é a do aparelho em `UserSettings`, se faltava). Depois atualiza a biblioteca de exercícios.
- **Atualização que falha** (erro na migração ou na conferência): o app grava a marca `gymtrack.db3.atualizacao-falhou` e não abre
  o banco — nem nas aberturas seguintes, para não copiar de novo um banco atualizado pela metade por cima da cópia boa. A tela
  inicial explica o problema e oferece restaurar a cópia de antes da atualização (o banco que falhou é guardado ao lado, como
  `.falhou`, para análise); a próxima abertura tenta atualizar de novo.
- Migrações: `20261205124209_InitialCreate`, `20261218191126_AddProfiles` e `20261219130722_AddBodyMeasurements`.
- **`AddProfiles`** (perfis locais): cria `Profiles`, `ProfileSettings` e `ProfileExerciseStates`, acrescenta `ProfileId` às 8 tabelas
  do treino e `OwnerProfileId` a exercícios e imagens, e refaz os índices por perfil. Num banco já usado, tudo o que existe vai para
  um **"Perfil principal"**: preferências copiadas de `UserSettings`, camada pessoal do catálogo copiada de `Exercises` (a imagem
  importada escolhida vira a preferida do perfil e a da biblioteca volta a ser a padrão), donos nos personalizados e nas imagens
  importadas, e o aparelho passa a abrir direto nesse perfil com o aviso único de perfis. Instalação nova não cria perfil: o app pede
  o primeiro. **Nada é apagado** (as colunas antigas ficam no banco). Coberta por um banco real da versão 1 (`tests/.../Fixtures/v1.zip`),
  pela comparação com a conversão de um backup do formato 1 e por cinco anos de histórico (~26,5 mil séries: cerca de 0,5 s no ambiente
  de testes, somando a cópia de segurança, a migração e a conferência).
  O `Down` existe só para desenvolvimento: devolve às colunas antigas os dados do perfil ativo, e os demais perfis ficam misturados.
- **`AddBodyMeasurements`** (corpo e peso): só cria a tabela `BodyMeasurements`, com os índices e as verificações acima e a FK
  `RESTRICT` para `Profiles`; nenhuma tabela existente muda. O peso inicial informado ao criar um perfil vira o primeiro registro.
- Criar uma nova migração (sem perda de dados):

  ```bash
  dotnet tool install -g dotnet-ef --version 10.0.15   # uma vez
  dotnet ef migrations add NomeDaMudanca \
    --project src/GymTrack.Infrastructure \
    --startup-project src/GymTrack.Infrastructure \
    --output-dir Persistence/Migrations
  ```

  Prefira colunas novas anuláveis ou com valor padrão; para renomear, use `RenameColumn` (não remover + adicionar).
  Os testes `Fresh_database_is_migrated_and_seeded` e `Reinitializing_an_existing_database_preserves_data` cobrem a criação do zero
  e a reinicialização de um banco existente sem perda; acrescente um teste de dados quando uma migração transformar colunas.
- **Biblioteca padrão** (`Seed/exercise-library.json`, 101 exercícios) e **manifesto de imagens** (`Seed/media-manifest.json`) são versionados.
  `LibraryVersion = versão da biblioteca × 1000 + versão do manifesto`; quando aumenta, o seeder insere/atualiza os exercícios pelo `SeedKey`
  sem tocar em favoritos, observações, descanso personalizado, arquivamento ou imagens escolhidas pelo usuário.

## Backup

Arquivo `.zip`:

| Entrada | Conteúdo |
|---|---|
| `manifest.json` | formato `GymTrack.Backup`, `FormatVersion` 3, versão do app e do schema, data, perfis, contagens, SHA-256 de `data.json` |
| `data.json` | todas as tabelas de **todos os perfis** (perfis com PIN em hash, preferências, camada pessoal do catálogo, programas, fichas, versões, exercícios personalizados, sessões, séries, recordes, peso e gordura corporal, estado do aparelho) |
| `media/user/*` | imagens importadas e fotos de perfil |

A restauração valida formato, versão, hash e consistência referencial (inclusive que nenhuma linha aponte para dados de outro perfil)
antes de alterar qualquer coisa, salva uma cópia de segurança dos dados atuais e substitui os dados de todos os perfis em uma única
transação (falha = nada muda); depois recalcula os recordes de cada perfil. Backups do **formato 1** (antes dos perfis) são convertidos
com as mesmas regras da migração `AddProfiles` (tudo vai para o "Perfil principal"); os do **formato 2** (antes do peso) restauram
sem registros de peso. Medições sem valor, fora das faixas do banco, com origem desconhecida ou importadas em duplicidade no mesmo
perfil são recusadas na validação. As exportações CSV trazem os treinos (`gymtrack-historico-….csv`) e o peso (`gymtrack-peso-….csv`: data, hora,
peso em kg, gordura e origem) do perfil em uso, com `;` e decimais com vírgula (Excel pt-BR).
