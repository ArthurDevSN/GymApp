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
| Agenda dos lembretes (só Android) | `reminder-plan.json` (cópia do plano agendado, refeita a cada agendamento, usada para montar os avisos e reagendá-los depois de religar o aparelho; no iOS o próprio sistema guarda os avisos pendentes) |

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
    Profiles ||--o{ BodyCircumferences : "ProfileId"
    Profiles ||--o{ ProgressPhotos : "ProfileId"
    Profiles ||--o{ DailyHealthValues : "ProfileId"
    Profiles ||--o{ ActivitySessions : "ProfileId"
    Profiles ||--o{ ImportBatches : "ProfileId"
    Profiles ||--o{ HealthConnections : "ProfileId"
    Profiles |o--o{ Foods : "personalizados (OwnerProfileId)"
    Foods ||--o{ ProfileFoodStates : ""
    Profiles ||--o{ ProfileFoodStates : "ProfileId"
    Profiles ||--o{ FoodEntries : "ProfileId"
    Foods ||--o{ FoodEntries : "RESTRICT"
    Profiles ||--o{ FavoriteMeals : "ProfileId"
    FavoriteMeals ||--o{ FavoriteMealItems : "CASCADE"
    Foods ||--o{ FavoriteMealItems : "RESTRICT"
    Profiles ||--o{ WaterEntries : "ProfileId"
    Profiles ||--o{ TrainingCycles : "ProfileId"
    TrainingCycles ||--o{ TrainingCyclePhases : "CASCADE"
    TrainingPrograms |o--o{ TrainingCyclePhases : "SET NULL"
    Profiles ||--o{ Reminders : "ProfileId"
    Profiles ||--o| SyncLinks : "ProfileId"
    Profiles ||--o{ SyncDocStates : "ProfileId"
    Profiles ||--o{ SyncPendingDocuments : "ProfileId"
```

## Tabelas

### Perfis

**`Profiles`** — perfis locais.
`Id`, `Name` (40), `PhotoPath` (400, em `media/user/`), `BirthDate`, `BiologicalSex` (0 não informado, 1 feminino, 2 masculino),
`HeightCm` (`CK_Profiles_Height`: 50–260), `Goal` (0 não informado, 1 emagrecimento, 2 manutenção, 3 hipertrofia,
4 condicionamento físico, 5 saúde e bem-estar — opção anterior ao 2.0, mantida —, 6 ganho de peso),
`ExperienceLevel` (0 não informado, 1 iniciante, 2 intermediário, 3 avançado; não altera regras de treino), `PinHash`, `RecoveryCodeHash` (200; PBKDF2-SHA256 com sal, nunca o PIN), `IsSample`, `CreatedAt`, `UpdatedAt`, `LastUsedAt`.

**`ProfileSettings`** — preferências de cada perfil (uma linha por perfil, `ProfileId` único): tema, unidade (kg/lb), descanso padrão,
comportamento do cronômetro, som, vibração, notificações, feedback tátil, tela ligada, RPE/RIR, incremento de carga, primeiro dia da semana
e as **metas diárias** opcionais (`DailyStepGoal`, `DailyCalorieGoalKcal`, `DailyProteinGoalG`, `DailyCarbsGoalG`, `DailyFatGoalG`,
`DailyFiberGoalG`, `DailyWaterGoalMl`; nulas = sem meta; faixas em `DailyGoalLimits`, conferidas ao salvar e na restauração)
e a configuração das **calculadoras de aquecimento e de anilhas** (GymTrack 2.0, fase 6; nulas = padrão do app): `BarWeightKg`
(0–100 kg; padrão 20 kg), `AvailablePlatesKg` (100; pesos em kg separados por `;`, com ponto decimal, de 0,1 a 100 kg, até 15
tamanhos; padrão 25/20/15/10/5/2,5/1,25 kg, ou 45/35/25/10/5/2,5 lb quando a unidade é lb), `WarmupScheme` (200; etapas
`percentual:repetições` separadas por `;`, de 10% a 95% em ordem crescente, até 8 etapas e 30 repetições; padrão `40:8;60:5;80:3`)
e `WarmupRestSeconds` (0–1800 s; nulo = o descanso do exercício). As faixas são conferidas ao salvar e na restauração
(`ProfileSettings.InvalidLoadingTools`); não há verificação no banco, porque acrescentar uma exigiria recriar a tabela no SQLite.
O **layout do Início** (GymTrack 2.0, fase 7) fica em `DashboardCards` (400; chaves dos cartões na ordem da tela, separadas
por `;`, com `-` antes das escondidas, por exemplo `next-workout;summary;-steps`) e `DashboardIndicators` (200; de 1 a 6 chaves
dos indicadores do Resumo, separadas por `;`). Nulos = o Início padrão. A leitura ignora chaves desconhecidas ou repetidas e
acrescenta, escondido, o cartão que faltar; a restauração recusa o texto inválido (`DashboardLayout.IsValid`). Os números dos
enums nunca são gravados, então reordenar o catálogo no código não muda o que está salvo.
Um perfil novo copia as preferências do perfil em uso (inclusive as das calculadoras) — menos as metas, que são pessoais — e pode
escolher a unidade de peso na criação.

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
`DurationSeconds`, `SuggestedWeightKg`, `RestSeconds`, `Notes` (500), `GroupNumber` (fase 6).
- `CK_TemplateExercises_Sets`: 1–20 séries e 0–10 aquecimentos. `CK_TemplateExercises_Reps`: `RepsMin <= RepsMax`. `CK_TemplateExercises_Rest`: 0–1800 s.
- Índice: (`TemplateVersionId`, `SortOrder`).
- **Grupos (bi-set, superset, tri-set…)**: exercícios **vizinhos** com o mesmo `GroupNumber` formam um grupo de 2 ou mais; `NULL`
  é exercício solto. O serviço normaliza ao salvar (`ExerciseGrouping.NormalizePlan`): números 1..k na ordem da ficha, número sozinho
  vira `NULL` e todos os membros recebem o descanso do último (o descanso vem no fim de cada rodada). Juntar, separar ou mover um
  grupo numa ficha já usada é mudança de estrutura: cria nova versão.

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
`PlannedSets`, `WarmupSets`, `RepsMin`, `RepsMax`, `PlannedDurationSeconds`, `SuggestedWeightKg`, `RestSeconds`, `PlannedNotes`, `Notes`,
`GroupNumber`, `ReplacedExerciseId` e `ReplacedExerciseName` (100) (fase 6).
- Índices: (`SessionId`, `SortOrder`), `ExerciseId` (busca do "último treino" deste exercício em **todos** os programas, inclusive arquivados).
- `GroupNumber` é o **snapshot do grupo** (mesma regra da ficha): copiado ao iniciar o treino e alterado só nesta sessão quando a
  pessoa junta, separa ou move exercícios durante o treino — a ficha não muda. O histórico lê os grupos daqui.
- **Troca de exercício só no treino**: o exercício executado fica em `ExerciseId` e no snapshot (nome, grupo muscular,
  equipamento, tipo, imagem); `ReplacedExerciseId`/`ReplacedExerciseName` guardam o exercício planejado que ele substituiu (os
  dois juntos, ou os dois nulos). `ReplacedExerciseId` **não tem FK** (o nome é o snapshot), mas conta como referência: um
  exercício personalizado citado só ali é arquivado, não apagado. Sem série concluída, o item é trocado no lugar; com séries
  concluídas, elas ficam no item original e as que faltam vão para um item novo logo depois dele (mesmo `TemplateExerciseId`).
  Voltar ao planejado limpa as duas colunas. Recordes e análises ficam com o exercício executado.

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

A recuperação muscular estimada, a tendência por exercício, a sugestão de deload e a sugestão de carga (GymTrack 2.0, fase 5)
são **derivadas** dessas tabelas a cada consulta e nunca gravadas: leem as séries concluídas de sessões finalizadas (com `Rpe` e
`Rir`), o grupo principal do snapshot (`WorkoutSessionExercises.MuscleGroupId`) e os grupos secundários do cadastro atual
(`ExerciseSecondaryMuscles`). Não há tabela nem coluna novas (veja docs/inteligencia-de-treino.md).

### Periodização

**`TrainingCycles`** — ciclo de treinamento (GymTrack 2.0, fase 6).
`Id`, `ProfileId`, `Name` (100), `StartDate`, `EndedOn` (encerramento antes do fim planejado; `NULL` = segue o plano),
`Notes` (2000), `IsSample`, `CreatedAt`, `UpdatedAt`.
- `CK_TrainingCycles_EndedOn`: `EndedOn >= StartDate`.
- Índices: (`ProfileId`, `StartDate`), `IsSample`.
- O fim planejado, a semana e a fase de hoje e a situação (planejado, em andamento, concluído, encerrado antes) são **calculados**
  (`CyclePlanner`): o ciclo começa em `StartDate`, as fases vêm uma depois da outra e o fim planejado é `StartDate` + 7 × semanas − 1.
  Nada disso é gravado.
- No mesmo perfil, dois ciclos não podem ter dias em comum (conferido pelo serviço ao criar, alterar e retomar). Encerrar grava
  `EndedOn` = hoje e libera as semanas seguintes; retomar limpa `EndedOn` se as semanas não estiverem em outro ciclo.
- Excluir um ciclo (confirmação na interface) apaga só o ciclo e as fases: programas e treinos não mudam.

**`TrainingCyclePhases`** — fases do ciclo, em sequência.
`Id`, `ProfileId`, `CycleId` (FK, cascade), `SortOrder`, `Kind` (1 adaptação, 2 hipertrofia, 3 força, 4 intensificação,
5 recuperação, 6 deload), `Weeks`, `ProgramId` (FK opcional para `TrainingPrograms`, **SET NULL**), `Notes` (500).
- `CK_TrainingCyclePhases_Weeks`: 1–26 semanas. `CK_TrainingCyclePhases_Kind`: 1–6.
- Índices: (`CycleId`, `SortOrder`), `ProgramId`.
- Limites conferidos pelo serviço e na restauração: de 1 a 12 fases e até 104 semanas por ciclo; início a partir de 2000.
- Associar um programa a uma fase **não o ativa** nem muda a ficha: a tela da fase oferece ativá-lo, com confirmação. Um programa
  apagado (só os nunca usados podem ser apagados) deixa a fase sem programa.
- Os treinos de cada semana e fase são contados a partir de `WorkoutSessions.SessionDate` (sessões concluídas do perfil) na hora da
  consulta; o ciclo não guarda sessões.

### Lembretes

**`Reminders`** — lembretes locais do perfil (GymTrack 2.0, fase 7). Só existem as linhas dos lembretes que a pessoa ligou ou
alterou alguma vez; sem linha, o lembrete está desligado com o horário sugerido (`ReminderRules.CreateDefault`).
`Id`, `ProfileId`, `Kind` (1 treino, 2 água, 3 registro de peso, 4 alimentação, 5 resumo semanal), `Meal` (só na alimentação:
1 café da manhã, 3 almoço, 7 jantar — os valores de `MealType`), `IsEnabled`, `TimeMinutes` (horário, em minutos desde a
meia-noite; na água, o primeiro do dia), `Days` (bits de `WeekDays`: 1 domingo, 2 segunda … 64 sábado), `IntervalMinutes` e
`EndTimeMinutes` (só na água), `CreatedAt`, `UpdatedAt`.
- `CK_Reminders_Kind`: 1–5. `CK_Reminders_Time`: 0–1439. `CK_Reminders_Days`: 1–127.
- `CK_Reminders_Meal`: há refeição se, e só se, o tipo é alimentação.
- `CK_Reminders_Water`: na água, intervalo de 120 a 240 min e último horário entre o primeiro e 23:59; nos outros tipos,
  intervalo e último horário nulos.
- Índices únicos: (`ProfileId`, `Kind`) quando `Meal` é nulo e (`ProfileId`, `Meal`) quando não é — um lembrete por tipo e
  um por refeição em cada perfil.
- As regras mais finas (água entre 6h e 22h e no máximo 8 avisos por dia; resumo semanal num único dia) ficam em
  `ReminderRules.Validate`, usada pela tela e pela restauração do backup.
- A agenda dos avisos **não** fica no banco: é recalculada (próximos 7 dias, até 60 avisos de todos os perfis) e entregue ao
  sistema. No Android, uma cópia do plano fica em `reminder-plan.json`, na pasta privada do app, só para montar os avisos e
  reagendá-los depois de religar o aparelho.

### Corpo

**`BodyMeasurements`** — histórico de peso e composição corporal de cada perfil (uma linha por medição).
`Id`, `ProfileId`, `MeasuredAt` (UTC), `MeasuredOn` (dia local da medição), `WeightKg` (sempre em kg), `BodyFatPercent`,
`LeanMassKg`, `FatMassKg`, `MuscleMassKg` (kg), `Notes` (500), `Source` (1 manual, 2 arquivo, 3 Health Connect, 4 HealthKit,
5 reservado para o Samsung Health), `ExternalId` (200, identificador do registro na origem), `Origin` (120, nome legível da origem),
`IsSample`, `CreatedAt`, `UpdatedAt`.
- `CK_BodyMeasurements_HasValue` (pelo menos um de peso, gordura, massa magra, massa de gordura ou massa muscular),
  `CK_BodyMeasurements_Weight` (> 0 e ≤ 1000 kg), `CK_BodyMeasurements_BodyFat` (0–100%), `CK_BodyMeasurements_LeanMass`,
  `CK_BodyMeasurements_FatMass` e `CK_BodyMeasurements_MuscleMass` (nulas ou > 0 e ≤ 1000 kg) e `CK_BodyMeasurements_Source`.
  A aplicação é mais estrita: peso de 20 a 400 kg (45 a 880 lb, conferido na unidade digitada), gordura de 2% a 75%, massas de 1 a
  400 kg (2 a 880 lb), nenhuma massa maior que o peso, massa magra + massa de gordura até o peso (tolerância de 0,5 kg), massa muscular
  até a massa magra, sem data no futuro.
- **Só o que foi informado é gravado.** Massa de gordura, massa magra e percentual que dá para calcular a partir do peso do mesmo
  registro (`BodyComposition.Resolve`) são calculados na exibição e marcados como "calculada"; massa muscular nunca é estimada.
- Índices: (`ProfileId`, `MeasuredOn`), `IsSample` e o único **filtrado** `IX_BodyMeasurements_ProfileId_Source_ExternalId`
  (`ExternalId IS NOT NULL`): o mesmo registro de uma origem entra uma vez só por perfil, então reimportar não duplica.
- Registros manuais têm `ExternalId` e `Origin` nulos e podem ser corrigidos. Os importados ficam como vieram: os de arquivo podem
  ser excluídos, e os da plataforma de saúde (fase 3) só saem pela origem ou por "Apagar dados importados" (veja "Atividade e saúde").
- Uma coluna por métrica (em vez de linhas "tipo + valor"): o registro manual guarda peso e gordura juntos e a correção não precisa
  manter pares de linhas; uma importação que traz cada métrica num registro próprio grava uma linha por registro.
- O gráfico e os resumos usam o **último registro de cada dia** (`BodyMetrics.DailyLast`); a lista mostra todos.

**`BodyCircumferences`** — medidas corporais (circunferências), uma linha por local medido em cada dia.
`Id`, `ProfileId`, `MeasuredOn`, `Site` (1 cintura, 2 abdômen, 3 peito, 4 quadril, 5 pescoço, 6 braço esquerdo, 7 braço direito,
8 antebraço, 9 coxa esquerda, 10 coxa direita, 11 panturrilha esquerda, 12 panturrilha direita), `ValueCm`, `Source`, `ExternalId`,
`Origin`, `IsSample`, `CreatedAt`, `UpdatedAt`.
- `CK_BodyCircumferences_Value` (> 0 e ≤ 400 cm), `CK_BodyCircumferences_Site` (1–12), `CK_BodyCircumferences_Source`.
  A aplicação aceita de 10 a 300 cm, sem data no futuro.
- Índices únicos **filtrados**: (`ProfileId`, `MeasuredOn`, `Site`) só para `Source = 1` (um valor manual por local e dia) e
  (`ProfileId`, `Source`, `ExternalId`) com `ExternalId IS NOT NULL` (reimportar não duplica). Índice em `IsSample`.
- Uma linha por local (em vez de 12 colunas): cada local tem histórico próprio e locais novos não exigem migração.
  Quando há valor manual e importado para o mesmo local e dia, vale o manual; nunca se somam.

**`ProgressPhotos`** — fotos de evolução. `Id`, `ProfileId`, `TakenOn`, `Category` (1 frente, 2 lado, 3 costas), `FilePath` (400,
caminho relativo em `media/user/`), `Notes` (500), `CreatedAt`, `UpdatedAt`. `CK_ProgressPhotos_Category`; índice
(`ProfileId`, `TakenOn`). O arquivo é apagado quando nenhuma linha (de nenhum perfil) o referencia mais. O peso mostrado com a foto
vem de `BodyMeasurements` (mesmo dia ou até 7 dias antes), não é copiado.

### Atividade e saúde

**`DailyHealthValues`** — total de uma métrica de atividade num dia, **por fonte**.
`Id`, `ProfileId`, `Date` (dia local), `Metric` (1 passos, 2 distância em metros, 3 energia ativa em kcal, 4 FC de repouso em bpm,
5 FC média em bpm), `Source` (mesmos valores de `BodyMeasurements.Source`), `Value`, `Origin` (120, apps de origem ou nome do
arquivo), `IsSample`, `CreatedAt`, `UpdatedAt`.
- `CK_DailyHealthValues_Metric` (1–5), `CK_DailyHealthValues_Source` e `CK_DailyHealthValues_Value` (0–500.000). A aplicação é
  mais estrita (`DailyMetricRules`): passos até 200.000, distância até 500 km, energia ativa até 20.000 kcal, frequência cardíaca de
  20 a 250 bpm, valores inteiros, sem dia no futuro.
- Índice **único** (`ProfileId`, `Date`, `Metric`, `Source`): uma linha por dia, métrica e fonte. Reimportar atualiza a linha da
  fonte em vez de duplicar, e as fontes ficam separadas. Índice em `IsSample`.
- **As fontes nunca são somadas.** A exibição, os resumos e o CSV usam uma fonte por dia e métrica (`ActivitySourcePolicy`):
  digitado no GymTrack › plataforma de saúde do aparelho (Health Connect/HealthKit) › Samsung Health (reservado) › arquivo.
  As demais continuam gravadas, com a origem, e aparecem em "Outras fontes" na tela do dia. Apagar o valor digitado volta a mostrar
  o da fonte seguinte (plataforma ou arquivo).
- Os totais da plataforma vêm da agregação do próprio Health Connect, que já resolve a sobreposição entre apps (o mesmo passo
  contado pelo relógio e pelo celular entra uma vez); por isso não há `ExternalId` aqui.

**`ActivitySessions`** — atividade física com início e fim (caminhada, corrida, bicicleta…), fora da musculação do GymTrack.
`Id`, `ProfileId`, `StartedAt` e `EndedAt` (UTC), `Date` (dia local do início), `Kind` (1 caminhada, 2 corrida, 3 bicicleta,
4 natação, 5 trilha, 6 musculação, 7 ioga, 8 pilates, 9 dança, 10 elíptico, 11 remo, 12 escada, 13 esportes, 14 HIIT, 15 artes
marciais, 16 alongamento, 99 outra), `Title` (120), `DistanceMeters`, `ActiveEnergyKcal`, `Steps`, `AverageHeartRate` (anuláveis:
só o que foi medido ou informado), `Notes` (500), `Source`, `ExternalId` (200), `Origin` (120), `IsSample`, `CreatedAt`, `UpdatedAt`.
- `CK_ActivitySessions_Period` (fim ≥ início), `CK_ActivitySessions_Kind`, `CK_ActivitySessions_Source` e faixas de distância
  (até 1.000 km), energia (até 20.000 kcal), passos (até 200.000) e frequência cardíaca (20–250 bpm). A aplicação aceita até 24 h
  de duração e nada no futuro.
- Índices: (`ProfileId`, `Date`), `IsSample` e o único **filtrado** (`ProfileId`, `Source`, `ExternalId`) com
  `ExternalId IS NOT NULL`: cada sessão da origem entra uma vez por perfil.
- Digitadas podem ser corrigidas e excluídas. As da plataforma de saúde são espelho da origem: não são editadas nem excluídas uma a
  uma (voltariam na próxima atualização); saem pela origem ou por "Apagar dados importados". Uma atividade que coincide no horário
  com um treino concluído do GymTrack (o mesmo esforço visto por dois apps) é só sinalizada na tela, nunca somada ao treino.

**`ImportBatches`** — registro de cada importação (arquivo ou plataforma): `Id`, `ProfileId`, `Source`, `Kind` (1 atualização,
2 histórico, 3 arquivo), `Status` (1 concluída, 2 parcial, 3 falhou), `StartedAt`, `FinishedAt`, `FromDate`, `ToDate`, `Added`,
`Updated`, `Removed`, `Skipped`, `Origin` (120), `Message` (500). `CK_ImportBatches_Source`, `CK_ImportBatches_Kind`,
`CK_ImportBatches_Status`; índice (`ProfileId`, `StartedAt`). Ficam os 100 mais recentes de cada perfil.

**`HealthConnections`** — ligação de um perfil com a plataforma de saúde de um aparelho: `Id`, `ProfileId`, `Provider`
(3 Health Connect, 4 HealthKit; `CK_HealthConnections_Provider`), `DeviceInstallationId` (64, identificador aleatório desta
instalação do app, gerado no aparelho; não identifica a pessoa), `Categories` (bits: 1 passos, 2 distância, 4 energia ativa,
8 exercícios, 16 peso, 32 composição corporal, 64 frequência cardíaca), `ConnectedAt`, `LastSyncAt` (última tentativa),
`LastSuccessAt` (última leitura completa), `HistoryFrom`, `HistoryImportedAt`, `CreatedAt`, `UpdatedAt`.
- Índices únicos (`ProfileId`, `Provider`) — uma ligação por perfil e plataforma — e (`Provider`, `DeviceInstallationId`) — um
  perfil por plataforma em cada aparelho, porque os dados de saúde do aparelho são de uma pessoa só.
- As permissões são do sistema operacional: a tabela guarda só as categorias escolhidas e o estado da sincronização. Uma ligação
  restaurada de um backup feito em outro aparelho fica **inativa** (o identificador não confere) até ser refeita.

As medições corporais da plataforma (peso, gordura, massa magra) entram em `BodyMeasurements` com `Source = 3` e `ExternalId`
`weight:`/`bodyfat:`/`lean:` + identificador do registro no Health Connect; não podem ser editadas nem excluídas uma a uma.
As importadas de arquivo podem ser excluídas, mas não editadas.

### Alimentação e hidratação

**`Foods`** — alimentos, com os valores da **quantidade de referência** (100 g, 200 ml, 1 unidade, uma porção de rótulo de 30 g…).
`Id`, `Name` (120), `Category` (1 cereais, 2 verduras e hortaliças, 3 frutas, 4 gorduras e óleos, 5 pescados, 6 carnes, 7 leite,
8 bebidas, 9 ovos, 10 açucarados, 11 miscelâneas, 12 industrializados, 13 preparados, 14 leguminosas, 15 nozes e sementes,
16 suplementos, 99 outros — os 15 primeiros são os grupos da Tabela Brasileira de Composição de Alimentos, TACO), `Description` (500),
`Unit` (1 g, 2 ml, 3 unidade), `ReferenceAmount`, `EnergyKcal` (obrigatório), `ProteinG`, `CarbsG`, `FatG`, `FiberG` (anuláveis:
**vazio é "não informado", nunca zero**), `OwnerProfileId`, `SeedKey` (80), `CreatedAt`, `UpdatedAt`.
- Como os exercícios: `OwnerProfileId` preenchido = alimento personalizado do perfil; nulo com `SeedKey` = item de uma biblioteca
  versionada (`CK_Foods_Origin`: exatamente um dos dois). **Nenhuma biblioteca é distribuída ainda**: o app não inventa valores
  nutricionais, e a inclusão de uma tabela de composição depende da decisão sobre a licença (veja ROADMAP.md).
- `CK_Foods_Unit`, `CK_Foods_Category`, `CK_Foods_Reference` (0 < referência ≤ 5.000), `CK_Foods_Energy` (0–20.000 kcal) e
  `CK_Foods_Nutrients` (0–5.000 g ou nulo). A aplicação também recusa valores impossíveis para a massa (`FoodRules.FitsMass`:
  proteínas + carboidratos + gorduras acima da quantidade em gramas, ou mais de 9,5 kcal por grama ou ml) e nome repetido entre
  os personalizados do perfil. Índices: `Name`, `OwnerProfileId` e o único filtrado `SeedKey`.
- Para incluir micronutrientes depois: colunas novas anuláveis em `Foods` e `FoodEntries` (nova migração) e um valor novo em
  `Nutrient`; os cálculos já tratam cada nutriente como "informado ou não".

**`ProfileFoodStates`** — camada pessoal do alimento (como `ProfileExerciseStates`): `Id`, `ProfileId`, `FoodId`, `IsFavorite`,
`IsArchived`, `UpdatedAt`. Único (`ProfileId`, `FoodId`); apaga junto com o alimento (`CASCADE`). Alimento usado em algum registro
ou refeição favorita é **arquivado**, não apagado; sem uso, é excluído de verdade.

**`FoodEntries`** — diário alimentar: `Id`, `ProfileId`, `Date` (dia local), `Meal` (1 café da manhã, 2 lanche da manhã, 3 almoço,
4 lanche da tarde, 5 pré-treino, 6 pós-treino, 7 jantar, 8 ceia), `SortOrder`, `FoodId`, `Quantity` (consumida, na unidade do
alimento) e o **snapshot** do alimento no momento do registro: `FoodName`, `Unit`, `ReferenceAmount`, `ReferenceEnergyKcal`,
`ReferenceProteinG`, `ReferenceCarbsG`, `ReferenceFatG`, `ReferenceFiberG`; `CreatedAt`, `UpdatedAt`.
- Grava-se a quantidade consumida e os valores da referência, **nunca os nutrientes já calculados**: o consumo é
  valor × quantidade ÷ referência, em `decimal`, e os totais somam os valores sem arredondar (arredonda-se só na exibição).
- Corrigir o alimento não muda os registros já feitos, a não ser que a pessoa peça ("corrigir também os registros já feitos",
  que reescreve o snapshot dos registros daquele alimento no perfil). Cada registro guarda a própria unidade, então trocar a
  unidade do alimento não muda os registros antigos; a troca é recusada se o alimento estiver numa refeição favorita (que guarda
  só a quantidade) ou junto com a correção dos registros (a quantidade deles está na unidade antiga).
- `CK_FoodEntries_Meal`, `CK_FoodEntries_Unit`, `CK_FoodEntries_Quantity` (0 < quantidade ≤ 5.000), `CK_FoodEntries_Reference`,
  `CK_FoodEntries_Energy`, `CK_FoodEntries_Nutrients`. FK `RESTRICT` para `Foods` (o banco recusa apagar um alimento com
  registros) e para `Profiles`. Índices (`ProfileId`, `Date`, `Meal`, `SortOrder`) e `FoodId`.

**`FavoriteMeals`** e **`FavoriteMealItems`** — refeições favoritas: `FavoriteMeals` (`Id`, `ProfileId`, `Name` (80), `Meal`
sugerida, `CreatedAt`, `UpdatedAt`; `CK_FavoriteMeals_Meal`) e itens (`Id`, `ProfileId`, `FavoriteMealId` com `CASCADE`, `FoodId` com
`RESTRICT`, `Quantity`, `SortOrder`; até 50 por refeição). Guardam só o alimento e a quantidade: aplicar a favorita registra cada item
com os valores **atuais** do alimento (o snapshot nasce no registro, como num registro avulso).

**`WaterEntries`** — água: `Id`, `ProfileId`, `Date` (dia local), `LoggedAt` (UTC), `AmountMl` (`CK_WaterEntries_Amount`: 10–5.000 ml),
`IsSample`, `CreatedAt`, `UpdatedAt`. Índices (`ProfileId`, `Date`) e `IsSample`. A meta diária é `ProfileSettings.DailyWaterGoalMl`.

Nada de energia é gravado: metabolismo basal, energia ativa estimada, gasto total e saldo são **calculados na exibição**
(`EnergyBalanceCalculator`, veja "Balanço energético" em ARCHITECTURE.md), a partir do peso (`BodyMeasurements`), do perfil
(altura, nascimento, sexo), da atividade (`DailyHealthValues`, `ActivitySessions`), dos treinos concluídos e do diário alimentar.

### Sincronização

Estado da sincronização opcional entre aparelhos (docs/sincronizacao.md, seção 12). É estado **do aparelho**: as três tabelas
são `IProfileOwned` (filtro global e carimbo do `ProfileId`), saem com o perfil e ficam **fora do backup** (exceção documentada
à invariante 7). A chave da conta e o token nunca ficam aqui: estão no armazenamento seguro do sistema.

**`SyncLinks`** — o vínculo do perfil com uma conta (no máximo um por perfil, índice único em `ProfileId`): `AccountId`
(identificador público derivado da chave), `Status` (1 ligada, 2 conta excluída), `Mode` (0 maior carimbo, 1 vale a conta,
2 vale o aparelho, até a primeira leitura completa), `Epoch` (identidade da conta no servidor), `DeviceId`, `Node` (este aparelho
nos carimbos), `LastClock` (o relógio nunca volta), `Cursor` (até onde as mudanças da conta foram lidas), `CreatedAt`,
`LastSyncAt`, `LastAttemptAt`, `FailureCount`, `RetryAt`, `LastProblem`, `BytesUsed` e `QuotaFullAt`.

**`SyncDocStates`** — um por documento conhecido (índice único em `ProfileId`, `Name`): `Name` (nome estável do documento,
`SyncDocName`), `Version` (a versão no servidor que o aparelho conhece), `Clock` e `Hash` (carimbo e SHA-256 do conteúdo
combinado com a conta; `Hash` nulo = excluído) e `PendingClock`/`PendingHash` (alteração deste aparelho ainda não enviada).

**`SyncPendingDocuments`** — documentos recebidos que ainda não puderam ser aplicados (índice único em `ProfileId`, `DocId`):
`DocId`, `Version`, `Payload` (o envelope **ainda cifrado**), `Name` e `Clock` (quando o envelope abriu), `RemoteHash`,
`LocalHash` (o conteúdo daqui quando ele chegou), `Issue` (o motivo, como `MissingReference`), `Rejected`, `AppVersion` (a versão do
app que o recebeu: os recusados são tentados de novo quando ela muda) e `ReceivedAt`.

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
- Migrações: `20261205124209_InitialCreate`, `20261218191126_AddProfiles`, `20261219130722_AddBodyMeasurements`,
  `20261220084147_AddProfileDetails`, `20261220090627_AddBodyEvolution`, `20261220095213_AddDailyActivity`,
  `20261221115522_AddNutrition`, `20261222101409_AddAdvancedTraining`, `20261222121816_AddDashboardAndReminders` e
  `20261229030414_AddSync`.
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
- **`AddProfileDetails`** (GymTrack 2.0, fase 1): só `ADD COLUMN` — `Profiles.ExperienceLevel` (padrão 0, "não informado") e as
  sete metas diárias anuláveis em `ProfileSettings`. Nenhuma tabela é recriada e nenhum dado muda.
- **`AddBodyEvolution`** (GymTrack 2.0, fase 2): acrescenta `LeanMassKg`, `FatMassKg`, `MuscleMassKg` e `Notes` (anuláveis) a
  `BodyMeasurements` e cria `BodyCircumferences` e `ProgressPhotos` (FK `RESTRICT` para `Profiles`). Como a verificação
  `CK_BodyMeasurements_HasValue` muda, o EF Core **recria** `BodyMeasurements` no SQLite (tabela temporária, `INSERT … SELECT` de
  todas as colunas, troca de nome, com as chaves estrangeiras desligadas durante a troca). Os registros existentes são copiados sem
  alteração; o teste `Body_evolution_migration_rebuilds_the_weight_table_without_losing_rows` desce até `AddProfileDetails`, grava
  pesos, sobe pelo `DatabaseInitializer` e confere linhas e valores.
- **`AddDailyActivity`** (GymTrack 2.0, fase 3): só cria `DailyHealthValues`, `ActivitySessions`, `ImportBatches` e
  `HealthConnections`, com os índices e as verificações acima e FK `RESTRICT` para `Profiles`. Nenhuma tabela existente muda e
  nenhum dado é copiado; o `Down` só apaga as quatro tabelas.
- **`AddNutrition`** (GymTrack 2.0, fase 4): só cria `Foods`, `ProfileFoodStates`, `FoodEntries`, `FavoriteMeals`,
  `FavoriteMealItems` e `WaterEntries`, com os índices e as verificações acima. Nenhuma tabela existente muda e nenhum dado é
  copiado; as metas de calorias, macronutrientes, fibras e água já existiam em `ProfileSettings` (fase 1). O `Down` só apaga as
  seis tabelas.
- GymTrack 2.0, fase 5 (inteligência de treinamento): **sem migração** — tudo é calculado a partir das tabelas de histórico.
- **`AddAdvancedTraining`** (GymTrack 2.0, fase 6): só `ADD COLUMN` anuláveis — `GroupNumber` em `WorkoutTemplateExercises` e em
  `WorkoutSessionExercises`, `ReplacedExerciseId` e `ReplacedExerciseName` em `WorkoutSessionExercises` e `BarWeightKg`,
  `AvailablePlatesKg`, `WarmupScheme` e `WarmupRestSeconds` em `ProfileSettings` — e cria `TrainingCycles` e `TrainingCyclePhases`
  (FK `RESTRICT` para `Profiles`, `CASCADE` do ciclo para as fases e `SET NULL` para `TrainingPrograms`). Nenhuma tabela é recriada
  e nenhum dado muda: fichas e treinos existentes ficam sem grupos e sem trocas, e as calculadoras usam os padrões. O `Down` só
  apaga as duas tabelas e as colunas novas.
- **`AddDashboardAndReminders`** (GymTrack 2.0, fase 7): só `ADD COLUMN` anuláveis — `DashboardCards` e `DashboardIndicators` em
  `ProfileSettings` — e cria `Reminders` (FK `RESTRICT` para `Profiles`, com as verificações e os índices acima). Nenhuma tabela é
  recriada e nenhum dado muda: todo perfil continua com o Início de antes e sem lembretes. Relatórios e PDF não têm tabela (são
  montados na hora). O `Down` só apaga a tabela e as duas colunas.
- **`AddSync`** (sincronização, etapa S3): só cria `SyncLinks`, `SyncDocStates` e `SyncPendingDocuments` (FK `RESTRICT` para
  `Profiles`, com os índices únicos acima). Nenhuma tabela existente muda e nenhum dado é copiado: todo perfil continua com a
  sincronização desligada. O `Down` só apaga as três tabelas.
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
| `manifest.json` | formato `GymTrack.Backup`, `FormatVersion` 9, versão do app e do schema, data, perfis, contagens, SHA-256 de `data.json` |
| `data.json` | todas as tabelas de **todos os perfis** (perfis com PIN em hash, preferências, camada pessoal do catálogo, programas, fichas, versões, exercícios personalizados, sessões, séries, recordes, peso e composição corporal, medidas, fotos de evolução, atividade diária por fonte, atividades físicas, registro de importações, ligações com plataformas de saúde, alimentos e a camada pessoal deles, diário alimentar, refeições favoritas, água, ciclos de treinamento e fases, lembretes, estado do aparelho; os grupos, as trocas de exercício, a configuração das calculadoras e o layout do Início vão nas próprias linhas de fichas, sessões e preferências) |
| `media/user/*` | imagens importadas, fotos de perfil e fotos de evolução |

A restauração valida formato, versão, hash e consistência referencial (inclusive que nenhuma linha aponte para dados de outro perfil)
antes de alterar qualquer coisa, salva uma cópia de segurança dos dados atuais e substitui os dados de todos os perfis em uma única
transação (falha = nada muda); depois recalcula os recordes de cada perfil. Backups do **formato 1** (antes dos perfis) são convertidos
com as mesmas regras da migração `AddProfiles` (tudo vai para o "Perfil principal"); os do **formato 2** (antes do peso) restauram
sem registros de peso; os do **formato 3** (antes das metas) restauram com experiência "não informada" e sem metas diárias; os do
**formato 4** (antes da evolução corporal) restauram sem medidas, sem fotos de evolução e sem composição/observações nos pesos; os do
**formato 5** (antes da atividade) restauram sem atividade diária, atividades físicas, importações e ligações; os do **formato 6**
(antes da alimentação) restauram sem alimentos, diário alimentar, refeições favoritas e água; os do **formato 7** (antes dos
recursos avançados) restauram sem grupos, sem trocas de exercício, com as calculadoras no padrão e sem ciclos; os do **formato 8**
(antes da fase 7) restauram com o Início padrão e sem lembretes. Depois de restaurar, a agenda dos lembretes é refeita a partir dos
perfis restaurados.
O estado da sincronização não vai no backup. Restaurar apaga `SyncLinks`, `SyncDocStates` e `SyncPendingDocuments` de todos os
perfis, e o app tira as chaves das contas do cofre do aparelho: a sincronização fica desligada até a pessoa entrar de novo com a
chave. Os backups do antigo app para
computador (removido) usam os mesmos formatos e restauram no celular do mesmo jeito. Testes: `Version_1_backup_is_converted_into_the_same_data_as_the_migrated_database`
(formato 1, backup gerado pela própria versão 1.0) e `Backups_in_older_formats_still_restore_with_the_data_they_carry`
(formatos 2 a 8, simulados tirando de um backup atual o que veio depois de cada formato).
Ligações com plataformas de saúde restauradas em outro aparelho (ou depois de reinstalar o app) ficam inativas até serem refeitas:
as permissões do sistema não vão no backup.
Medições sem valor, fora das faixas do banco, com origem desconhecida ou importadas em duplicidade no mesmo perfil são recusadas na
validação, assim como medidas com local ou valor inválido, duas medidas manuais do mesmo local no mesmo dia e fotos com ângulo
inválido ou caminho fora de `media/user/`, atividade diária ou física fora das faixas do banco ou repetida (dia, métrica e fonte;
origem e identificador externo), importações com tipo ou situação desconhecidos e ligações com plataforma desconhecida, sem
identificador do aparelho ou repetidas (perfil e plataforma; plataforma e aparelho), alimentos fora das faixas do banco, sem
origem ou com item de biblioteca repetido, registros do diário e itens de refeição favorita que apontem para um alimento
inexistente ou personalizado de outro perfil, refeição favorita de outro perfil, água fora da faixa e camada pessoal de alimento
repetida, número de grupo menor que 1, troca de exercício com só o id ou só o nome do planejado, configuração das calculadoras
fora das faixas, ciclos sem nome ou encerrados antes do início e fases de ciclo inexistente, de outro perfil, com tipo ou semanas
fora das faixas, com programa de outro perfil ou que passem de 12 fases ou 104 semanas no ciclo, layouts do Início inválidos e
lembretes que não passem em `ReminderRules.Validate` ou repitam tipo ou refeição no mesmo perfil.

As exportações CSV trazem os treinos (`gymtrack-historico-….csv`; uma linha por série, com o grupo — por exemplo, `A1 (Bi-set)` —
e o exercício planejado quando houve troca, nas colunas `Grupo` e `No lugar de`), o peso (`gymtrack-peso-….csv`: data, hora, peso em kg, gordura, origem, massa magra, massa de gordura, massa muscular e observações — só os
valores gravados, sem os calculados) e a atividade diária (`gymtrack-atividade-….csv`: data, passos, distância em km, energia ativa,
FC de repouso, FC média e fontes — um valor por dia e métrica, como exibido), o diário alimentar (`gymtrack-alimentacao-….csv`:
data, refeição, alimento, quantidade, unidade, calorias, proteínas, carboidratos, gorduras e fibras consumidas — vazio quando o
alimento não informava o nutriente) e a água (`gymtrack-agua-….csv`: data, hora e ml) do perfil em uso, com `;` e decimais com
vírgula (Excel pt-BR). O CSV de atividade tem as mesmas colunas aceitas pela importação de atividade.
