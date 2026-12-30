# Arquitetura do GymTrack

## Visão geral

Clean Architecture com dependências apontando para dentro; um app só para celular (Android primeiro, iOS compatível)
sobre um núcleo sem dependência de interface:

```
GymTrack.Mobile ──► GymTrack.Infrastructure ──► GymTrack.Application ──► GymTrack.Domain
      │                                                ▲
      └────────────────────────────────────────────────┘ (ViewModels usam apenas serviços de aplicação)

GymTrack.Server ──► GymTrack.Application   (servidor da sincronização, fora do app)
```

Domain, Application e Infrastructure continuam projetos separados (`net10.0` puro): as regras não podem depender de
EF Core nem de MAUI. Os projetos de teste rodam sem as cargas de trabalho do MAUI nem um emulador:
- `UnitTests`, sobre a Application;
- `IntegrationTests`, sobre a Infrastructure com SQLite real;
- `Server.Tests`, sobre o servidor, contra um PostgreSQL local.

| Projeto | Responsabilidade | Depende de |
|---|---|---|
| **Domain** (`net10.0`) | Entidades, enums e regras de negócio puras e testáveis: `VolumeCalculator`, `OneRepMaxCalculator`, `PersonalRecordCalculator`, `LoadSuggestionCalculator`, `TemplateVersioningPolicy`, `NextTemplateSuggester`, `PerformanceComparer`, `ProgressCalculator`, `FrequencyCalculator`, máquina de estados da sessão (pausar/retomar/finalizar). | — |
| **Application** (`net10.0`) | Casos de uso (serviços), contratos de persistência (`IUnitOfWork`, repositórios), `IBackupService`, `IMediaStorage`, `IClock`, validação com mensagens em pt-BR, DTOs e textos/formatadores (`Labels`). | Domain |
| **Infrastructure** (`net10.0`) | EF Core 10 + SQLite (`GymTrackDbContext`, migrações, repositórios, unidade de trabalho), inicializador do banco (WAL + backup antes de migrar), seed da biblioteca de exercícios (JSON embutido), armazenamento de mídia em disco, backup/restauração. | Application |
| **Mobile** (`net10.0-android`, `net10.0-ios`) | .NET MAUI: Shell com 5 abas, páginas XAML com bindings compilados, ViewModels (CommunityToolkit.Mvvm), design system, serviços de plataforma (cronômetro, exportação de arquivos, compartilhamento, seletor de fotos, permissões, leitura do Health Connect). | Infrastructure (composição) |
| **Server** (`net10.0`, ASP.NET Core) | Servidor da sincronização (etapa S2), sem interface e fora do app: contas, aparelhos e documentos cifrados no PostgreSQL (EF Core com Npgsql e migrações próprias), limites de uso e página de exclusão da conta. | Application |

## Decisões principais

### Persistência: EF Core + SQLite
Escolhido em vez do sqlite-net-pcl porque os requisitos pedem relacionamentos, chaves estrangeiras, restrições,
índices, transações e **migrações versionadas sem perda de dados** — recursos nativos do EF Core.

- **Unidade de trabalho de curta duração**: cada caso de uso cria um `IUnitOfWork` (um `DbContext` novo via
  `IDbContextFactory`). Evita contextos longos (vazamento de memória/dados obsoletos), padrão recomendado para apps móveis.
- **Repositórios por agregado** (não genéricos), com consultas específicas: último desempenho de um exercício,
  séries planas para análises (`SetRecord`), dias de treino, uso de exercícios.
- **Transações explícitas** (`InTransactionAsync`) em operações com várias etapas: ativar programa (desativa o anterior
  antes de ativar o novo, respeitando o índice único), finalizar sessão + recalcular recordes, corrigir/excluir histórico,
  dados de exemplo, restauração de backup.
- `decimal` é gravado como `REAL` (conversão global) para permitir ordenação/agregação no SQLite; `DateTime` sempre em UTC.
- IDs são **GUID v7** (ordenados por tempo): facilitam backup/restauração e futura sincronização sem conflitos.
- WAL (`PRAGMA journal_mode=WAL`) e chaves estrangeiras ativadas.
- **Fora da thread de interface**: o provedor SQLite executa as operações "assíncronas" do EF Core de forma síncrona.
  Por isso cada caso de uso cria a unidade de trabalho com `await uowFactory.CreateAsync()` (awaitable próprio em
  `Application/Common/Background.cs`), que continua o restante do método no pool de threads; o ViewModel retoma
  na thread de interface ao receber o resultado. Backup/restauração usam `await Background.Switch()`.
  Gravações de configurações são serializadas (`SemaphoreSlim`) para manter a ordem dos toques.

### Histórico imutável e versionamento
Requisito central do produto. Implementado em três camadas de proteção:

1. **Versões de ficha** (`WorkoutTemplateVersion`): ao salvar uma ficha, `TemplateVersioningPolicy` compara a estrutura
   (exercícios, ordem, séries, aquecimento, repetições, duração, carga, descanso, observações). Se houve mudança e a versão
   atual **já foi usada por alguma sessão**, uma nova versão é criada; se nunca foi usada, é editada no lugar.
   Nome, observações e dias da ficha não são estruturais.
2. **Snapshot na sessão**: `WorkoutSession`/`WorkoutSessionExercise` copiam nome do programa e da ficha, número da versão,
   nome do exercício, grupo muscular, equipamento, tipo, unilateralidade, caminho da imagem e todo o planejamento.
   A exibição do histórico **nunca** depende dos dados atuais do exercício ou da ficha.
3. **Exclusão lógica**: exercícios e fichas referenciados são arquivados, nunca apagados. Excluir um programa
   definitivamente (dupla confirmação) mantém as sessões — as chaves de origem viram `NULL` (`ON DELETE SET NULL`)
   e o snapshot preserva os nomes. Arquivos de imagem antigos não são apagados (podem estar em snapshots).

A "mesma ficha" entre programas duplicados é identificada por `LineageId`, permitindo comparar sessões de programas diferentes.

### Perfis locais
Várias pessoas podem usar o mesmo aparelho, cada uma com os próprios dados, sem login nem internet.

- **O que é de cada perfil**: programas, fichas e versões, treinos, séries, recordes, preferências (`ProfileSettings`),
  exercícios personalizados e imagens importadas. A camada pessoal do catálogo (favorito, observações, descanso próprio,
  arquivado e imagem preferida de cada exercício) fica em `ProfileExerciseStates`. **Compartilhados**: a biblioteca de
  exercícios, os grupos musculares e o estado do aparelho (`DeviceSettings`: perfil ativo, "Perguntar o perfil ao abrir",
  último backup, versão da biblioteca).
- **Isolamento no banco** (`GymTrackDbContext`): toda tabela pessoal implementa `IProfileOwned` e tem `ProfileId` (inclusive as
  filhas, como séries e exercícios da ficha), com **filtro global** pelo perfil do contexto. Ao gravar, as inclusões recebem o
  perfil do contexto (carimbo) e qualquer alteração em linha de outro perfil, da biblioteca ou sem perfil ativo é recusada
  (**falha fechada**). A biblioteca só é alterada pelo seeder (contexto sem perfil); backup, restauração e exclusão de perfil
  usam um escopo de manutenção explícito (`ForAllProfiles`) com `IgnoreQueryFilters()`.
- **Sessão do perfil** (`ProfileSession`, `ICurrentProfile`): decide a abertura (`GetStartAsync`), entra no perfil, pede o PIN e
  sai dele. Cada unidade de trabalho nasce ligada ao perfil ativo (ou a um perfil explícito com `CreateForProfileAsync`) e não
  muda de perfil no meio do caso de uso. Ao trocar, o treino em andamento do perfil anterior é **pausado** (continua salvo e é
  retomado ao voltar) e o cronômetro de descanso, que tem dono, é encerrado.
- **PIN opcional** (`PinHasher`): 4 a 8 números, guardados só como hash PBKDF2-SHA256 com sal (120 mil iterações), com um
  **código de recuperação** (XXXX-XXXX-XXXX, mostrado uma vez, também só como hash) que entra no perfil e remove o PIN.
  Depois de 5 erros, a espera dobra a cada erro (30 s até 5 min). O PIN protege as telas do perfil, **não o arquivo do banco**:
  quem copia o banco lê os dados sem o PIN.
- **Abertura do app**: instalação nova pede o primeiro perfil (só o nome é obrigatório); banco migrado abre direto no
  "Perfil principal" com um aviso único no Início ("Agora o GymTrack tem perfis"); com vários perfis, abre o último usado
  ou a lista, se "Perguntar o perfil ao abrir" estiver ligado. O PIN é pedido ao abrir e ao trocar de perfil.
- **Troca de perfil na interface** (`ProfileFlow`): grava o que está pendente, confirma se uma ficha aberta tem
  alterações não salvas e se há treino em andamento (que será pausado), pede o PIN e abre o Início do outro perfil com o tema
  e o cronômetro dele. As telas de abertura (`StartPage`, criar, escolher, PIN) ficam fora do Shell e um novo `AppShell` é
  montado ao entrar no perfil. O perfil em uso aparece no Início, com o avatar que abre a troca.
- **Exclusão** (`ProfileService.DeleteAsync`): definitiva e sem cópia oculta. A tela oferece fazer um backup antes, mostra o que
  será apagado e pede o nome digitado e o PIN, se houver. O último perfil não pode ser excluído. Apaga todas as linhas e
  arquivos do perfil (fotos e imagens importadas) e mantém os dos outros.
- **Dados do perfil** (GymTrack 2.0, fase 1): nome, foto, nascimento (a idade é calculada, `Profile.AgeOn`), sexo biológico,
  altura, objetivo (emagrecimento, hipertrofia, ganho de peso, manutenção, condicionamento físico; "saúde e bem-estar" continua
  aceito para quem já escolheu), **experiência com musculação** (informativa: não muda nenhuma regra de treino) e a **unidade de
  peso**, escolhida já na criação (o peso inicial é lido nessa unidade) e alterável na edição (grava a preferência).
- **Metas diárias** (`ProfileSettings.Daily*`, `DailyGoals`, `SettingsService.UpdateGoalsAsync`): passos, calorias, proteína,
  carboidratos, gorduras, fibras e água, todas opcionais. As faixas aceitas ficam no Domain (`DailyGoalLimits`) e são conferidas
  ao salvar e ao restaurar um backup; a entrada aceita números inteiros com separador de milhar ("8.000"). Metas são pessoais:
  um perfil novo copia as preferências do perfil em uso, mas não as metas. Nenhuma meta é sugerida ou calculada sem dados.
- **Resumo do perfil** (`ProfileService.GetOverviewAsync`, textos em `OverviewText`): dados pessoais, metas definidas, corpo
  (peso atual, inicial, variação, gordura) e treino (treinos concluídos, primeiro e último, tempo e volume totais, programa
  ativo, exercícios personalizados), sempre do **perfil ativo**. Telas `ProfileSummaryPage` e `DailyGoalsPage` nos dois apps,
  abertas pela edição do perfil e por Ajustes.
- **Dados de exemplo** (`SampleDataService`): ficam num **perfil de exemplo próprio**, criado sem trocar de perfil (a tela
  oferece entrar nele) e removido por inteiro; o perfil de exemplo não usa PIN.
- **Atualização do banco que falha**: se a migração falhar ou não passar na verificação (chaves estrangeiras, integridade e a
  mesma quantidade de linhas em cada tabela que já existia), o app não abre o banco — nem nas aberturas seguintes — e a tela
  inicial oferece restaurar a cópia feita antes da atualização (veja DATABASE.md).

### Corpo e peso
- **Dados** (`BodyMeasurement`, tabela pessoal `BodyMeasurements`): uma linha por medição, com peso (kg), gordura corporal (%),
  massa magra, massa de gordura e massa muscular (kg) e observações opcionais, momento em UTC e o dia local (`MeasuredOn`), **origem** (`DataSource`: manual, arquivo, Health Connect, HealthKit;
  Samsung reservado), identificador externo e nome da origem. O índice único por perfil + origem + identificador externo
  impede que um registro importado entre duas vezes; os importados não são editáveis. Os de arquivo podem ser excluídos; os da
  plataforma de saúde acompanham a origem e só saem por lá ou por "Apagar dados importados" (a tela de registro fica só leitura). O nome da origem aparece
  como ela é (`Labels.Source`: "Health Connect", "Apple Saúde", "Samsung Health") — exceção deliberada à regra de não citar
  plataformas, porque identifica de onde o dado veio.
- **Regras** (`BodyMeasurementService`): peso obrigatório no registro, de 20 a 400 kg ou de 45 a 880 lb (conferido na unidade
  das preferências), gordura de 2% a 75%, data e hora locais convertidas para UTC (`IClock.ToUtc`) e nunca no futuro.
  O peso é gravado em kg com 4 casas (ida e volta em lb sem desvio) e exibido na unidade das preferências.
  Massas de 1 a 400 kg (2 a 880 lb), nenhuma maior que o peso, magra + gordura até o peso (tolerância de 0,5 kg, arredondamentos
  de balança) e muscular até a magra; observações até 500 caracteres.
- **Composição** (`BodyComposition.Resolve`, Domain): grava só o que foi informado; na exibição completa o que dá para calcular
  com o peso do mesmo registro — massa de gordura = peso × % ou peso − massa magra; massa magra = peso − massa de gordura;
  % = massa de gordura ÷ peso — e marca esses valores como **calculados** ("· calculada", com a explicação de que são estimativas).
  Massa muscular nunca é estimada (não se deduz de peso e gordura). Medições informadas nunca são sobrescritas por cálculos.
- **Tendência** (`WeightTrend`, Domain): média móvel exponencial que respeita o tempo entre pesagens —
  `tendência += (1 − (1 − α)^dias) × (peso − tendência)`, com α = 0,1 por dia — para que uma semana sem pesagens não valha como
  um dia só. Sobre o último registro de cada dia, calcula também a média móvel de 7 dias de calendário, a variação contra a
  semana anterior (média dos últimos 7 dias − média dos 7 anteriores), o peso inicial e atual, a variação total e a variação da
  tendência em 30, 90, 180 e 365 dias (vazia quando não há pesagem antes do início da janela: "histórico mais curto").
  `CompareWithPrevious` compara o período escolhido com o anterior de mesma duração. Pesagens com data futura são ignoradas.
- **Evolução › Corpo** (`GetProgressAsync`): o mesmo período da Evolução de treino; gráficos e resumos usam o **último registro de
  cada dia** (`BodyMetrics.DailyLast`); variação = último dia − primeiro dia do período (só com dois dias ou mais); último peso e
  última gordura independem do período. A análise da tendência usa o histórico inteiro (o período só recorta o gráfico); o gráfico
  mostra o peso de cada dia e a tendência tracejada; a composição mostrada é a do registro mais recente que tenha alguma.
  Telas: segmento Corpo em Evolução (atalhos para Medidas e Fotos), registro/correção com composição e observações
  (`WeightEntryPage`) e histórico por mês com a variação em relação ao registro anterior (`WeightHistoryPage`).
  Os textos dos resumos ficam em `BodyText` (Application).
- **Medidas** (`BodyCircumference`, `BodyCircumferenceService`): 12 locais (cintura, abdômen, peito, quadril, pescoço, braços,
  antebraço, coxas e panturrilhas), uma linha por local e dia, de 10 a 300 cm. O registro é por dia: preencher só o que mediu;
  esvaziar um campo apaga aquele local naquele dia; mudar a data move o dia inteiro (recusa se a nova data já tem medidas).
  Cada local tem histórico próprio (variação desde a anterior e desde a primeira) e há comparação entre duas datas. Valor manual
  vale mais que importado do mesmo local e dia; os dois nunca se somam. Telas: `MeasurementsPage` e `MeasurementEntryPage`.
- **Fotos de evolução** (`ProgressPhoto`, `ProgressPhotoService`): a imagem vem da galeria (seletor do sistema, sem
  permissão de armazenamento), reduzida a 1600 px, e é guardada por `IMediaStorage` em `media/user/`; a linha guarda data, ângulo (frente,
  lado, costas) e observações. Se a gravação no banco falhar, o arquivo é apagado. A linha do tempo agrupa por mês com filtro por
  ângulo; a comparação põe duas fotos lado a lado com o intervalo, o peso de cada dia (mesmo dia ou até 7 dias antes) e um aviso
  quando os ângulos diferem. Excluir uma foto apaga o arquivo se nenhuma outra linha de nenhum perfil o usa (`MediaCleanup`,
  o mesmo usado na exclusão de perfil). Telas: `ProgressPhotosPage`, `ProgressPhotoPage` e `PhotoComparePage`.
- **Peso inicial**: ao criar um perfil, o peso informado (opcional) vira o primeiro registro, na mesma gravação do perfil; na
  edição do perfil o peso não é um campo, e sim o último registro com o botão "Registrar".
- Entra no backup (peso desde o formato 3; composição, observações, medidas e fotos desde o formato 5), na exclusão de perfil
  (linhas e arquivos das fotos), nos dados de exemplo (16 pesagens em 8 semanas, 4 com gordura; medidas de 8 locais em 3 datas;
  nenhuma foto) e no CSV de peso (só valores gravados). Uma coluna por métrica em vez de linhas "tipo + valor": a correção manual
  não precisa manter pares de linhas.

### Atividade e saúde (GymTrack 2.0, fase 3)
- **Dados** (veja DATABASE.md): totais diários por fonte (`DailyHealthValues`: passos, distância, energia ativa, FC de repouso e
  média), atividades físicas com início e fim (`ActivitySessions`), registro das importações (`ImportBatches`) e a ligação do
  perfil com a plataforma de saúde do aparelho (`HealthConnections`). Todas são tabelas pessoais (`IProfileOwned`): filtro,
  backup (formato 6) e exclusão de perfil.
- **Uma fonte por dia e métrica** (`ActivitySourcePolicy`, Domain): digitado › plataforma de saúde › Samsung Health (reservado)
  › arquivo. As fontes **nunca se somam** (somar o relógio, o celular e um arquivo contaria o mesmo dia duas ou três vezes); as
  demais ficam guardadas e aparecem como "outras fontes". Médias contam só dias com dado (dia sem dado não é zero). Faixas e
  arredondamento em `DailyMetricRules`. Atividade que coincide no horário com um treino concluído é só sinalizada.
- **Casos de uso** (Application): `ActivityService` (visão de 30 dias, dia, registro manual do dia e de atividades),
  `ActivityImportService` (CSV de atividade diária, registro das importações) e `HealthSyncService` (ligar, desligar, atualizar,
  importar histórico, apagar importados). Textos em `ActivityText` e `HealthPrivacyText`.
- **Contrato de plataforma** (`IHealthDataProvider`, Application): estado da plataforma, categorias suportadas e concedidas,
  pedido de permissões, totais diários, sessões e medições corporais de um período, acesso ao histórico e tela de permissões
  do sistema. Implementações: `HealthConnectProvider` (Android 14+, API `android.health.connect` do próprio sistema, só
  leitura) e `UnavailableHealthDataProvider` (Android 10–13 e iOS, com o HealthKit pendente), que explica por que a
  integração não está disponível e mantém o CSV. `IAppInstallation` dá um identificador aleatório desta instalação
  (`AppInstallation`, guardado em `Preferences`).
- **Regras da sincronização** (`HealthSyncService`):
  - Permissões pedidas só quando a pessoa liga a integração e escolhe as categorias; a de histórico, só em "Importar histórico".
    Uma categoria conta como concedida apenas com todas as suas permissões. Categoria com permissão retirada não é lida nem
    apagada: o que já entrou fica.
  - **Um perfil por plataforma em cada aparelho** (os dados de saúde do aparelho são de uma pessoa): ligar num segundo perfil é
    recusado com o nome do perfil já ligado. Essa verificação lê as ligações de todos os perfis
    (`HealthConnectionRepository.FindProfileOnDeviceAsync`, `IgnoreQueryFilters()` só para devolver o id do perfil) — exceção
    documentada à regra de usar `IgnoreQueryFilters()` só em manutenção.
  - Atualização automática ao entrar no perfil e ao voltar ao app (`HealthFlow`, em segundo plano, no mínimo a cada 15 min) e
    manual. Relê os últimos 30 dias e **espelha** esse período (o que mudou ou foi apagado na origem muda aqui); depois de uma
    ausência, recupera também os dias desde a última leitura completa, até 365 dias, sem apagar nada neles.
  - Histórico: escolhe-se o período (último ano, 2 ou 5 anos), lido em blocos de 30 dias do mais recente para o mais antigo,
    com progresso; só acrescenta e atualiza (uma leitura vazia por falta de acesso nunca apaga dados antigos). Se o Health
    Connect limitar as leituras (cota), a importação para, guarda o que leu e pode ser repetida depois sem duplicar.
  - Leituras fora das transações; cada bloco gravado numa transação própria. A sincronização grava sempre no perfil em que
    começou (unidade de trabalho do perfil fixada), mesmo que outro perfil seja aberto no meio. Uma sincronização por vez.
  - Totais diários vêm da agregação do próprio Health Connect por dia local (ela já resolve a sobreposição entre apps);
    sessões e medições entram uma vez por registro da origem (`ExternalId`); a distância e a energia de uma sessão vêm só dos
    registros do mesmo app de origem no intervalo da sessão.
  - Desligar mantém os dados (opção de apagá-los junto); "Apagar dados importados" remove só o que veio da plataforma, e o CSV
    tem a própria exclusão. Nada é gravado no Health Connect.
- **Telas**: Evolução › Atividade (hoje, últimos 30 dias com gráficos de passos e energia, atividades e
  dias recentes), `ActivityDayPage` (registro manual do dia e outras fontes), `ActivitySessionPage` (atividade digitada ou
  importada, só leitura quando importada) e `HealthIntegrationPage` (ligação, categorias, histórico, dados importados, CSV e
  registro de importações). Sem plataforma de saúde disponível (Android 10–13, iOS), a mesma tela explica o motivo e mantém
  a importação e a exportação por CSV.
- **Privacidade**: dados de saúde ficam no SQLite local, entram no backup do usuário e saem só por exportação dele. A tela de
  privacidade exigida pelo Health Connect (`HealthPrivacyActivity`, aberta pelo alias `ViewPermissionUsageActivity`) mostra o
  mesmo texto da seção de privacidade da tela de Integrações (`HealthPrivacyText`).
- **Dados de exemplo**: 30 dias de atividade digitada e 3 atividades no perfil de exemplo, removíveis com ele. O CSV exportado
  (`CsvExportService.BuildActivityCsvAsync`) usa as mesmas colunas da importação.

### Alimentação, água e balanço energético (GymTrack 2.0, fase 4)
- **Dados** (veja DATABASE.md): alimentos (`Foods`, no modelo de `Exercises`: personalizados com `OwnerProfileId`, biblioteca
  versionada por `SeedKey` preparada mas vazia) com a camada pessoal `ProfileFoodStates` (favorito, arquivado), diário
  (`FoodEntries`, com o snapshot dos valores da referência), refeições favoritas (`FavoriteMeals`, `FavoriteMealItems`) e água
  (`WaterEntries`). As tabelas pessoais implementam `IProfileOwned` (filtro, carimbo, backup formato 7 e exclusão de perfil).
  As metas são as de `ProfileSettings` (fase 1), sempre definidas pela pessoa.
- **Regras** (Domain, `Services/Nutrition.cs`): `NutritionCalculator.ForQuantity` (valor × quantidade ÷ referência, em
  `decimal`) e `Sum` (soma os valores sem arredondar as parcelas; arredonda-se só na exibição). `NutrientTotal` guarda o total
  dos valores informados e quantos registros não informaram o nutriente; `NutritionTotals.IsUnknown` marca o nutriente que
  nenhum registro informou — a exibição mostra "—", não "0 g", e as médias de 30 dias ignoram esses dias (**vazio não é zero**).
  `GoalProgress` compara consumo e meta sem inventar meta; `FoodRules` (faixas e `FitsMass`, que pega valores impossíveis para a
  quantidade) e `HydrationRules` (10–5.000 ml; atalhos de 200, 300 e 500 ml).
- **Casos de uso** (Application): `FoodService` (busca sem acentos, categorias, favoritos, recentes, criar, corrigir — e, se
  pedido, os registros já feitos —, excluir o que nunca foi usado ou arquivar, restaurar), `NutritionService` (dia com as 8
  refeições, registrar, corrigir quantidade, refeição e dia, excluir, copiar refeição, refeições favoritas, refeições dos últimos
  30 dias para reutilizar, histórico de 30 dias e a visão de Evolução › Nutrição), `HydrationService` (dia, 30 dias, registrar,
  corrigir e excluir) e `EnergyService` (dia e últimos 14 dias). Textos em `NutritionText` e `EnergyText`.
- **Balanço energético** (Domain, `Services/Energy.cs`; tudo é calculado na exibição e apresentado como estimativa):
  - Metabolismo basal pela equação de Mifflin–St Jeor (Mifflin et al., 1990) com o último peso registrado até o dia (sem nenhum
    antes, o primeiro depois), a altura, a idade e o sexo biológico do perfil; só a partir de 18 anos. Faltando um dado,
    `EnergyDataGap` diz qual, e a tela pede esse dado em vez de supor um valor.
  - Energia ativa: a registrada no dia (uma fonte por dia, `ActivitySourcePolicy`) é usada **sozinha**, porque já inclui as
    caminhadas e os treinos medidos pelo aparelho. Sem ela, estimativa local em que **cada minuto conta uma vez**: onde
    atividades e treinos se sobrepõem (o mesmo treino no GymTrack e no relógio, a mesma caminhada vinda de dois apps) vale um
    só registro — o com energia registrada, depois o treino do GymTrack, depois a fonte de maior prioridade. Atividades sem
    energia e treinos de musculação usam (MET − 1) × peso × horas com os METs do Compêndio de Atividades Físicas de 2024
    (Herrmann et al.), sem as pausas do treino; tipos sem valor genérico (dança, esportes, outra) ficam de fora e são listados.
    Passos fora das atividades: passos × peso ÷ 3.000 kcal (CADENCE-Adults: cerca de 100 passos por minuto ≈ 3 METs); os
    passos dados durante uma atividade que já entrou saem da conta.
  - Gasto total = basal + energia ativa (sem o basal não há total); saldo = consumido − gasto total, só nos dias com alimentos
    registrados. A média do gasto usa só os dias estimados e é mostrada como referência: o app não define a meta de calorias.
    O GymTrack não importa "calorias totais" de plataformas de saúde, só a energia ativa, para o basal nunca entrar duas vezes.
- **Telas**: `FoodDiaryPage` (8 refeições; opções de cada uma: adicionar alimento, reutilizar uma refeição
  anterior, aplicar uma favorita, salvar como favorita e copiar para outra refeição), `FoodsPage` (busca; com destino, escolher o
  alimento a registrar), `FoodEditPage`, `FoodEntryPage` (registrar ou corrigir, com a prévia da quantidade), `MealsPage`
  (favoritas e anteriores), `NutritionDetailsPage`, `HydrationPage` e `EnergyBalancePage`, além do segmento Nutrição de
  Evolução. As telas de um dia herdam de `NutritionDayViewModel` (dia escolhido, anterior e seguinte, sem dias futuros; a carga
  atrasada de um dia trocado é descartada). Dia e refeição viajam na rota (`NutritionQuery`: `date=aaaa-mm-dd`, `meal=1..8`).
- **Quantidades** digitadas com `NumberParser.ParseAmount` (`Helpers/Helpers.cs`): "37,5" e "37.5" são 37,5; "1.500" e
  "1.250,75" usam o ponto como separador de milhar. Campos inteiros continuam com `ParseInt`.
- **Dados de exemplo**: 14 dias de água no perfil de exemplo (`IsSample`) e nenhum alimento — valores nutricionais de exemplo
  pareceriam reais. CSVs do diário (`BuildFoodCsvAsync`, nutrientes consumidos por registro) e da água (`BuildWaterCsvAsync`).

### Inteligência de treinamento (GymTrack 2.0, fase 5)
Regras, limites e exemplos em [docs/inteligencia-de-treino.md](docs/inteligencia-de-treino.md). Resumo da arquitetura:

- **Sem dado novo**: recuperação, tendência, deload e progressão são **derivados** das sessões finalizadas do perfil ativo,
  calculados a cada abertura da tela e nunca gravados. Sem migração e sem mudança no backup (que era o formato 7). As análises leem
  `SetRecord` (agora com RPE e RIR) e o mapa de grupos secundários (`IExerciseRepository.GetSecondaryMusclesAsync`).
- **Regras** (Domain): `EffortCalculator` (repetições em reserva a partir de RIR, RPE ou série até a falha);
  `Analytics/MuscleRecovery.cs` (`MuscleRecoveryCalculator`: fadiga residual por grupo com queda exponencial, comparada com a
  sessão habitual da própria pessoa; faixas baixa/intermediária/elevada, previsão, estímulo semanal e prontidão de uma ficha);
  `Analytics/TrainingTrends.cs` (`PlateauDetectionCalculator`, que exige 4 sessões em 3 semanas e mostra os indicadores, e
  `DeloadRecommendationCalculator`, com cinco sinais e três níveis); `LoadSuggestionCalculator.Suggest(ProgressionInput)`
  (dupla progressão com as duas últimas sessões, RPE/RIR e a tendência; a sobrecarga antiga delega para ela e dá o mesmo
  resultado sem esses dados).
- **Casos de uso** (Application): `MuscleRecoveryService` (estimativa, grupos recentes e mais recuperados, fichas do programa
  ativo ordenadas pela prontidão, próxima do rodízio via `DashboardService.SuggestNextTemplateAsync`) e
  `TrainingIntelligenceService` (tendência de um exercício e análise geral com o deload). `SessionService` passa a ler as duas
  últimas sessões do exercício (`ISessionRepository.GetRecentPerformancesAsync`) e a tendência para a sugestão de carga.
  Textos em `RecoveryText`, `TrendText` e `DeloadText` (sempre "estimativa", nunca "medida").
- **Nada é automático**: as sugestões não bloqueiam o início de um treino nem alteram fichas, programas ou cargas; iniciar
  uma ficha pela tela de recuperação usa o mesmo `WorkoutLauncher` do Início.
- **Telas**: `RecoveryPage` (aberta por Evolução › Treino), cartão "Tendência (últimas 8 semanas)" em
  `ExerciseProgressPage` e uma segunda linha na sugestão de carga do treino quando há estagnação ou queda.
- **Mapa corporal**: desenho próprio (formas simplificadas, sem arte de terceiros) em `Helpers/BodyMapGeometry.cs`:
  caminhos SVG numa caixa de 100 × 230 por figura, espelhados. Desenhado por `Controls/BodyMapView` (`GraphicsView`), com as
  cores das faixas (`Palette.Recovery`: `Danger`, `Warning` e `Success`, com os tons do tema claro `LightDanger`,
  `LightWarning` e `LightSuccess`). A lista ao lado repete os dados em texto.

### Recursos avançados do treino (GymTrack 2.0, fase 6)
Regras, limites e exemplos em [docs/recursos-avancados.md](docs/recursos-avancados.md). Resumo da arquitetura:

- **Grupos (bi-set, superset, tri-set, giant set, circuito)**: só uma coluna, `GroupNumber`, na ficha e no snapshot da sessão —
  vizinhos com o mesmo número formam um grupo de 2 ou mais. Todas as regras ficam em `Domain/Services/ExerciseGrouping.cs`:
  normalizar (1..k, número sozinho vira solto), letras e códigos (A1, A2…; depois de Z, AA), tipo derivado do tamanho e dos
  músculos (`ExerciseGroupKind`), juntar, separar, mover (dentro do grupo troca com o vizinho; na ponta, o grupo inteiro anda;
  um solto passa pelo grupo inteiro) e o descanso da rodada (o do último membro). `GroupSequence.After` decide, depois de cada
  série concluída, se a pessoa vai para o próximo exercício da rodada (sem descanso) ou descansa (fim da rodada). Os grupos
  entram na estimativa de duração da ficha e na comparação de estrutura do versionamento (juntar ou separar numa ficha usada
  cria versão). Durante o treino, `SessionService.JoinWithNextAsync`/`SeparateFromGroupAsync`/`MoveExerciseAsync` mudam só a
  sessão; as séries continuam registradas uma a uma.
- **Troca de exercício só no treino**: `SubstitutionRanker` (Domain) ordena candidatos do mesmo grupo muscular principal por
  músculos secundários, equipamento, tipo, lateralidade, favoritos e histórico do perfil, incluindo quantas vezes o candidato
  já substituiu este exercício (`ISessionRepository.GetSubstitutionCountsAsync`). `SessionService.GetSubstitutesAsync` monta a
  tela e `SubstituteAsync` troca: sem série concluída, troca o item; com séries concluídas, elas ficam e as que faltam vão para
  um item novo logo depois. O snapshot do item passa a ser o do exercício executado, com `ReplacedExerciseId`/`ReplacedExerciseName`
  do planejado; a ficha nunca muda. `ExerciseRepository.IsReferencedAsync` também olha `ReplacedExerciseId`.
- **Calculadoras**: `Domain/Services/LoadingTools.cs` — `WarmupScheme`/`WarmupCalculator` (etapas em % da carga de trabalho,
  arredondadas ao incremento do perfil, sem repetir nem chegar à carga de trabalho), `PlateCalculator` (programação dinâmica em
  centésimos; exata ou as mais próximas abaixo e acima) e `PlateInventory` (anilhas disponíveis em texto `;`). A configuração
  pessoal fica em `ProfileSettings` (kg) e chega à tela pelo `LoadingSettings` (Application), que converte para a unidade de
  exibição e grava `NULL` quando o valor é o padrão. `SessionService.ApplyWarmupAsync` troca as séries de aquecimento do
  exercício pelas calculadas (só antes da primeira série concluída) e `SetCompletedAsync` usa `WarmupRestSeconds` depois de
  um aquecimento.
- **Periodização**: `TrainingCycle` e `TrainingCyclePhase` (tabelas pessoais, `IProfileOwned`) e `Domain/Services/Periodization.cs`
  (`CyclePlanner`: datas das fases, semanas, posição e situação no dia, sobreposição). `CycleService` (Application) valida,
  impede ciclos sobrepostos no perfil, encerra e retoma, e conta os treinos de cada semana e fase pelas datas das sessões.
  Associar um programa a uma fase não o ativa: a tela oferece ativá-lo com confirmação, pelo `ProgramService` de sempre.
- **Telas**: no treino, cartões agrupados com código e borda, "Trocar exercício (só neste treino)" no menu do exercício
  (`ExerciseSubstitutePage`) e "Aquecimento e anilhas" (`CalculatorsPage`, que também abre por Configurações › Treino); no editor
  de ficha, "Agrupar com o próximo/anterior" e "Separar do grupo", com o descanso só no último do grupo; no histórico, o grupo
  e a troca aparecem no detalhe do treino. Periodização: cartão em Programas → `CyclesPage`, `CycleDetailPage` (fases e
  calendário por semana) e `CycleEditPage`. Desenhos em código: `PlateBarView` (barra com as anilhas de um lado, espelhadas) e
  `CyclePhaseBar` (faixa das fases com a marca de hoje), com as cores de `Palette.Phase` (`Info`, `ChartAccent`, `Danger`,
  `Warning`, `Success` e `TextTertiary`). Textos em `Text/AdvancedTrainingText.cs` (`GroupText`, `SubstitutionText`,
  `LoadingText`, `CycleText`).
- **Dados**: migração `AddAdvancedTraining` (colunas anuláveis e duas tabelas novas; nada é recriado), backup formato 8,
  CSV do histórico com `Grupo` e `No lugar de`, dados de exemplo com um bi-set, um superset e um ciclo de 12 semanas.

### Início, relatórios, lembretes e acessibilidade (GymTrack 2.0, fase 7)
Regras, limites e exemplos em [docs/inicio-relatorios-lembretes.md](docs/inicio-relatorios-lembretes.md). Resumo da arquitetura:

- **Início configurável**: `DashboardLayout` (`Domain/Services/Dashboard.cs`) é o catálogo de cartões e indicadores com chaves
  de texto estáveis (o número do enum nunca é gravado), as operações de mostrar, esconder e mover e duas leituras — tolerante
  para o que está no banco, estrita (`IsValid`) para o backup. O padrão reproduz o Início de antes da fase 7. O layout fica em
  duas colunas de `ProfileSettings` (`DashboardCards`, `DashboardIndicators`; nulo = padrão). `DashboardService.GetHomeAsync`
  monta `HomeData`: o treino de sempre (`DashboardData`) mais `HomeCards`, em que cada cartão novo só é calculado quando está
  visível. Os cartões reaproveitam as regras de cada área (fonte única por dia na atividade, `NutritionTotals`, tendência do
  peso, `MuscleRecoveryCalculator`, `CyclePlanner`) e nada é gravado. Textos em `Text/HomeText.cs`; telas `DashboardPage`
  (cartões por `DataTemplateSelector`) e `HomeCustomizePage`.
- **Relatórios**: `ReportPeriods` (Domain) define semana, mês e ano, o trecho comparado (no período em andamento, os mesmos
  primeiros dias do anterior), a navegação e as partes dos gráficos. `ReportService.BuildAsync` monta o `PeriodReport` na
  hora, a partir do histórico do perfil ativo, com a regra de cada tela de origem; `ReportText.Document` transforma o
  relatório em `ReportDocument` (seções, linhas, notas e gráfico de barras), o mesmo conteúdo para a tela, o PDF e o CSV
  (`ReportCsv`). Tela `ReportsPage` (Evolução › Relatórios).
- **PDF sem dependências**: `Infrastructure/Reports` gera o PDF em C# puro: `PdfDocument` (objetos, xref, fontes Type 0/CID
  com `ToUnicode`, estrutura marcada `StructTreeRoot` com H1, H2, P e Figure, artefatos, `Lang` pt-BR, `DisplayDocTitle`) e
  `TrueTypeFont` (leitura do TTF, medidas, quebra de linha e subconjunto que mantém os ids dos glifos e os componentes, com
  as somas de verificação refeitas). As Inter vêm de `Mobile/Resources/Fonts` como recursos embutidos do Infrastructure
  (link no csproj, sem cópia). Contrato `IReportPdfRenderer` (Application); `BackupFlow.SharePdfAsync` grava o arquivo e
  oferece salvá-lo no aparelho ou compartilhá-lo, como os CSV.
- **Lembretes**: `Reminder` (tabela pessoal, `IProfileOwned`) e `Domain/Services/Reminders.cs` — `ReminderRules` (padrões,
  validação também usada pelo backup, horários do dia), `ReminderPlanner` (próximos 7 dias, o que já foi feito hoje, limite
  de 60 com prioridade) e `ReminderFacts` (o que o perfil registrou hoje). `ReminderService` (Application) grava as
  configurações e monta o plano de **todos os perfis** (`CreateForProfileAsync`), com texto genérico para perfis com PIN;
  `ReminderLink` leva perfil, tipo, refeição e dia no aviso. No Mobile, `ReminderScheduler` junta pedidos seguidos numa
  execução só, fora da thread da interface, e entrega o plano a `IReminderPlatform` (vazio se as notificações não estão
  permitidas); `ReminderNavigator` guarda o toque por até 10 minutos e abre a tela quando o perfil certo está ativo.
  - Android (`Platforms/Android/AndroidReminders.cs`): um `AlarmManager.SetAndAllowWhileIdle` (inexato, `RTC_WAKEUP`) por
    aviso, com até 60 vagas fixas para cancelar tudo de uma vez; o plano fica em `reminder-plan.json` (pasta privada) para o
    `ReminderReceiver` montar a notificação (canal "Lembretes", visibilidade privada, ícone `ic_stat_reminder`) e o
    `ReminderRescheduleReceiver` refazer os alarmes depois de religar, atualizar o app ou mudar o relógio. O toque chega à
    `MainActivity` (`OnCreate`/`OnNewIntent`).
  - iOS (`Platforms/iOS/IosReminders.cs`): `UNCalendarNotificationTrigger` por aviso (identificadores `gymtrack.reminder.N`,
    trocados por inteiro a cada plano); o toque é lido no `RestNotificationDelegate` do cronômetro. Não compilado neste
    ambiente.
  - O plano é refeito ao entrar num perfil, ao voltar ao app e ao sair dele (`Window.Resumed`/`Stopped`), ao mudar um
    lembrete, ao criar ou renomear um perfil, ligar ou tirar o PIN, carregar ou remover o exemplo
    (`ProfileFlow.RefreshReminders`) e depois de restaurar um backup ou trocar e excluir perfis. Tela `RemindersPage` (Configurações › Lembretes).
- **Acessibilidade**: títulos dos estilos `H1`/`H2`/`SectionTitle` como cabeçalhos; ícones do estilo `Icon` fora da árvore de
  acessibilidade, com descrição só nos que informam algo; `ChartText` (Application) descreve gráficos e o calendário de
  treinos em texto; `Labels.Performance`, `Labels.SetName` e `Labels.WeekDayName` dão nomes falados às setas, séries e dias;
  campos com `SemanticProperties.Hint`; chips com `SpokenText` e área de toque de 44.
- **Dados**: migração `AddDashboardAndReminders` (duas colunas anuláveis em `ProfileSettings` e a tabela `Reminders`), backup
  formato 9. Os relatórios, o PDF e os cartões não gravam nada.

### Sincronização entre aparelhos (etapas S1, S2 e S3; servidor ainda não publicado)
A sincronização é opcional e fica desligada por padrão. O protocolo, os formatos e as regras estão em
[docs/sincronizacao.md](docs/sincronizacao.md). O app só sincroniza num build com o endereço do servidor
(`-p:GymTrackSyncServer=https://…`); sem ele, não tem a tela nem a permissão `INTERNET` no Release. O servidor existe, mas não
foi publicado.

- **Domain (`Domain/Sync`)**:
  - `SyncDocKind` e `SyncDocName` definem os tipos de documento, a ordem de aplicação e os nomes estáveis. `SyncItemRef`
    faz as referências: `lib:` mais a `SeedKey` para a biblioteca, `own:` mais o id para itens próprios.
  - `SyncScope` define o que sai do aparelho.
  - `SyncClock` e `HybridLogicalClock` formam o relógio lógico híbrido.
  - `SyncConflict`, `TemplateVersionNumbering` e `ActiveProgramRule` são as regras de junção.
- **Application (`Application/Sync`)**:
  - `AccountKey` é a chave da conta: 128 bits em 28 caracteres de Base32 de Crockford, com verificação.
  - `SyncKeys` faz a derivação HKDF-SHA256: identificador da conta, segredo de acesso, chave dos dados e chave dos
    identificadores.
  - `SyncEnvelope` comprime com Deflate e cifra com AES-256-GCM, com dados autenticados que ligam o envelope à conta e ao
    documento.
  - `SyncModels` traz `SyncDocument` com o hash e `SyncApplyReport`.
  - O contrato é `ISyncDocumentStore`; os textos ficam em `Text/SyncText.cs`.
  - Tudo usa só a criptografia do próprio .NET, sem biblioteca externa.
- **Infrastructure (`Infrastructure/Sync`)**:
  - `SyncDocs.cs` define o formato JSON canônico (geração de código do System.Text.Json, campos desconhecidos detectados pelo
    contrato).
  - `SyncDocumentStore` lê os documentos do perfil.
  - `SyncDocumentStore.Apply` aplica os recebidos com as regras dos serviços, numa transação com um ponto de salvamento por
    documento, e recalcula os recordes com `PersonalRecordService.RebuildForExercisesAsync`.
  - Tudo roda no contexto do perfil, com o filtro global e a falha fechada do `GymTrackDbContext` e sem
    `IgnoreQueryFilters()` novo.
  - A recusa do contexto (`GymTrackDbContext.RefusedMessage`) vira `DatabaseRefused` só para o documento que a causou.
- **Contrato (`Application/Sync/SyncApi.cs`)**: caminhos, modelos em JSON (com geração de código), códigos de erro e
  limites. O app (S3) e o servidor usam o mesmo arquivo.
- **Servidor (`src/GymTrack.Server`, S2)**, uma API sem interface e exceção aprovada à regra "só celular":
  - `Data/SyncDbContext` tem as três tabelas e as migrações do servidor;
  - `Accounts.cs` traz as contas, os aparelhos e o token (`AccountService`, `DeviceTokenHandler`);
  - `Documents.cs` traz o envio com versão esperada e cota, e a leitura em páginas (`DocumentService`);
  - `Endpoints.cs` tem as rotas, e `Http.cs`, os limites por IP e por conta e as respostas de erro;
  - `SyncServer` monta a ordem dos middlewares, a exigência de HTTPS e os cabeçalhos;
  - `DatabaseSetup` e `ServerCommands` fazem o comando `migrate` e dão as permissões mínimas ao papel da API;
  - `InactiveAccountPurge` exclui as contas abandonadas;
  - `wwwroot/excluir-conta` é a página de exclusão da conta, sem nada externo.

  O servidor não depende da Infrastructure: não abre envelopes nem conhece o banco do app.
- **App (S3)**:
  - Domain: `SyncLink`, `SyncDocState` e `SyncPendingDocument` (`Entities/SyncState.cs`, migração `AddSync`, fora do backup);
    `SyncSchedule` (gatilhos e espera depois de falhas) e `SyncExchangeRules` (detecção e decisão) em `Sync/SyncEngineRules.cs`.
  - Application: `SyncService` (ligar, sincronizar, aparelhos, desligar, excluir a conta; uma operação por vez) e `SyncEngine`
    (detecção por hashes, leitura em páginas, aplicação, novas tentativas e envio com versão esperada). `SyncClient.cs` traz
    `ISyncApiClient`, `SyncApiException`, `SyncSecrets` (chave e token no `ISecureStore`) e `SyncDeviceLabel` (nome do
    aparelho cifrado). `SyncChangeMarker` avisa que algo foi gravado, para a detecção ao sair do app não ler tudo à toa.
  - Infrastructure: `Sync/SyncApiClient.cs` é o cliente HTTP do contrato (JSON com geração de código, tempo limite de 90 s,
    falhas pelo tipo, nunca pela mensagem; um sucesso fora do contrato, como uma página da hospedagem, conta como servidor
    indisponível), e `SyncStateRepository` guarda o estado.
  - Mobile: `SyncPage` e `SyncViewModel` (Configurações › Sincronização entre aparelhos), `SyncFlow` (gatilhos, lembretes e
    recarga das telas), `SecureStore` (Keystore no Android, Keychain no iOS) e `KeyClipboard`. A propriedade de build
    `GymTrackSyncServer` liga tudo isso e a permissão `INTERNET` (`Platforms/Android/SyncPermission.cs`).
  - A restauração do backup pausa a sincronização (`SyncService.PauseAsync`), apaga o estado e as chaves; a exclusão de um
    perfil passa por `SyncService.DeleteProfileAsync`, que tira o aparelho da conta.
- **Próximas etapas**:
  - S4: publicação no Neon e no Render, que depende do dono do projeto. A imagem (`src/GymTrack.Server/Dockerfile`, com o
    `.dockerignore` da raiz) e o Blueprint (`render.yaml`) estão prontos; o passo a passo está na seção 14 de
    docs/sincronizacao.md.
  - S5: build Release com o endereço do servidor, Play Console e teste fechado no celular.

### Recordes pessoais como dado derivado
`PersonalRecordCalculator` percorre o histórico em ordem cronológica e produz a linha do tempo de recordes
(maior carga, maior 1RM estimado — Epley até 12 repetições —, maior volume na sessão, mais repetições por carga,
mais repetições/duração/distância conforme o tipo). A tabela `PersonalRecords` guarda apenas as marcas atuais e
o valor anterior, e é **recalculada** ao finalizar, corrigir ou excluir sessões e após restaurar backups.
Séries de aquecimento não contam para recordes; empates não geram recorde; a primeira marca de um exercício não é "celebrada".

### Regras de volume e métricas
- Volume = Σ (carga × repetições) das séries **concluídas** (regra da especificação), apenas para exercícios com carga externa.
- Peso corporal + carga: considera somente a carga adicional (o peso do usuário já é registrado desde a etapa 2, mas ainda não
  entra no volume nem no 1RM — mudança de regra que exige decidir como tratar os treinos antigos).
- Assistido: a carga registrada é a assistência; menor é melhor; sem volume.
- Unilateral: carga e repetições por lado; o volume soma os dois lados (×2).
- Duração/cardio: métricas de tempo e distância; sem carga, volume ou 1RM.
- `ExerciseMetrics` centraliza quais métricas cada tipo aceita, e a interface só mostra as compatíveis.

### Execução do treino e recuperação
Cada alteração de série é gravada no banco (campos de texto com atraso de 0,7 s; conclusão imediata), com gravações
serializadas por um `SemaphoreSlim`. Se o app for encerrado, a sessão continua `InProgress/Paused` no banco e a tela
inicial oferece **retomar, finalizar ou descartar**. Sessões esquecidas abertas por horas são finalizadas no horário
da última série. A duração desconta o tempo pausado.

### Cronômetro de descanso
- `RestTimerService` (multiplataforma) guarda o **horário de término em UTC**; o tempo restante é sempre
  `término − agora`, correto com o app minimizado, tela bloqueada ou processo reiniciado (estado persistido em `Preferences`).
- No Android, `RestTimerForegroundService` (tipo `specialUse`) exibe a contagem regressiva na notificação/tela de bloqueio
  (`Chronometer` do sistema) e dispara som/vibração no horário exato com um *wake lock* parcial com tempo limite.
  Canais de notificação silenciosos; som e vibração seguem as configurações do app.
- No iOS não há serviço em primeiro plano: `IosRestTimerPlatform` agenda uma **notificação local** para o horário de término
  (refeita a cada pausa, +15 s ou reinício; removida ao pular/cancelar). Ela toca mesmo com o app suspenso, e
  `RestNotificationDelegate` faz o aviso aparecer também com o app aberto. Sem permissão de notificações, o próprio app
  toca/vibra ao terminar (`IRestTimerPlatform.AlertNow`, só com o app aberto). Contagem regressiva contínua na tela de
  bloqueio exigiria Live Activities (extensão em Swift) — fora do escopo.

### UI e MVVM
- `CommunityToolkit.Mvvm` (propriedades parciais `[ObservableProperty]`, `[RelayCommand]`), sem regras de negócio no code-behind.
- **Bindings compilados** (`x:DataType`) em todas as páginas e templates — seguros para *trimming* e mais rápidos.
- `BasePage` repassa o ciclo de vida ao ViewModel; `BaseViewModel.RunAsync` converte exceções de validação/regra em diálogos amigáveis.
- Navegação via Shell (rotas registradas) e `INavigationService`; diálogos via `IDialogService` (testáveis/substituíveis).
- Design system em `Resources/Styles` (cores com `AppThemeBinding`, estilos de cards, chips, campos e botões), fonte Inter,
  ícones Material Design Icons (subconjunto de 124 glifos, 15 KB, gerado com `pyftsubset` a partir de `@mdi/font` 7.4.47
  com os códigos de `Helpers/Icons.cs`), gráficos LiveCharts2, heatmap e mapa corporal desenhados com `GraphicsView`.
- Tema dourado com modo escuro (padrão) e claro. No claro, texto e ícones dourados usam um tom escuro (`LightAccentText`,
  contraste ≥ 4,5:1 sobre o branco) e gráficos/heatmap usam `LightChartAccent`. Cores usadas em código ficam em
  `Helpers/Palette` (espelho de `Colors.xaml`). O tema escolhido também fica em `Preferences` para a primeira tela já abrir
  com ele. No Android, `SystemBars` ajusta as barras do sistema a cada troca de tema e `values`/`values-night` definem o
  destaque nativo (cursor, calendário); no iOS, a cor de destaque da janela é um dourado dinâmico (claro/escuro).
- Interface pensada para uma mão: alvos de toque ≥ 44 dp, botão de conclusão de série à direita, campos numéricos com seleção total ao focar,
  cronômetro fixo na parte inferior, tela mantida ligada durante o treino.
- Acessibilidade (MAUI 10, Android e iOS): `SemanticProperties.HeadingLevel` nos estilos de título; o estilo `Icon` tira os
  glifos da leitura de tela (`AutomationProperties.IsInAccessibleTree=False`) e um ícone que informa algo sozinho recebe
  `SemanticProperties.Description` e `IsInAccessibleTree="True"`. `Entry`, `DatePicker` e `TimePicker` usam
  `SemanticProperties.Hint`, não `Description`: no Android o MAUI põe a descrição também no texto do campo editável (o
  TalkBack leria "descrição, valor" e atrapalharia a edição), enquanto a dica vai só para o `HintText` do nó. `Switch`,
  `CheckBox`, botões só com ícone e imagens usam `Description`. Gráficos e desenhos em código descrevem o conteúdo em texto
  (`ChartText`) ou saem da leitura quando o texto ao lado já traz os dados.

### Imagens dos exercícios
- Todas as mídias ficam em disco (`AppData/media`): `bundled/` (copiadas do pacote na primeira execução de cada versão) e `user/` (importadas).
- **94 exercícios têm imagem de execução** em `src/GymTrack.Mobile/Resources/Raw/media/bundled/exercises/` (1200×900, figura
  centralizada numa área segura de 840×740 para caber nos recortes quadrados e 3:2 das telas; duas cores, tinta `#26211B` sobre `#F8F4EC`):
  77 ilustrações do Everkinetic (CC BY-SA 4.0) em PNG de 16 cores e 17 fotos/ilustrações do Wikimedia Commons em JPEG.
  Todas são adaptações redistribuídas sob a licença do original; autor, licença, link e alterações de cada uma estão em
  `docs/licenses/imagens-exercicios.md` e no manifesto. Nada é carregado da internet (sem hotlink).
- **75 dessas ilustrações também têm GIF animado** (`<nome>.gif` ao lado do PNG, campo `animation` do manifesto): os dois quadros
  que o Everkinetic publica para o exercício (relaxamento e contração), com o mesmo recorte, alternados a cada 1 s. Gerados por
  `tools/gifs-everkinetic.py`. O GIF aparece animado só nas telas de destaque — detalhe do exercício e ampliação (aberta também
  pela miniatura no treino) —, via `MediaImage.Animated` (`Image` com `IsAnimationPlaying`). Listas, fichas e histórico
  continuam com o PNG, mais leve. A animação é achada pelo caminho da imagem estática (`ExerciseLibrarySeeder.AnimationFor`), então
  snapshots de sessões (que guardam o PNG) não mudam. Sem animação: as 17 fotos do Commons, a remada unilateral (o outro quadro é
  de outro movimento) e a prancha lateral (isometria).
- Os **7 exercícios restantes** (barra fixa assistida, remada na máquina, elevação lateral na polia, face pull, agachamento goblet,
  elevação pélvica e rosca de punho inversa) usam o **placeholder identificado** do grupo muscular (arte própria, selo "PLACEHOLDER"),
  porque não houve imagem livre verificável que mostrasse exatamente o exercício.
- **Incluir ou trocar uma imagem**: coloque o arquivo na pasta acima, registre-o em `src/GymTrack.Infrastructure/Seed/media-manifest.json`
  (licença, autor e fonte reais), atualize `docs/licenses/imagens-exercicios.md` e incremente `version` do manifesto e
  `BundledMediaRevision` em `Services/AppStartup.cs`. O seeder atualiza os registros sem sobrescrever imagens escolhidas pelo
  usuário.
- A legenda mostra "licença · autor"; ao ampliar, a legenda inclui o link do original.
- O usuário pode importar fotos da galeria (seletor do sistema, sem permissão de armazenamento; redimensionadas para 1600 px, com rotação EXIF).
- `ExerciseMedia.MediaType` já prevê GIF e vídeo (os GIFs da biblioteca não são registros próprios: acompanham a imagem pelo manifesto).

### Backup
- `.zip` com **todos os perfis** (formato 9): `manifest.json` (formato, versão, versão do app/schema, perfis, SHA-256 dos dados),
  `data.json` (todas as tabelas, serializadas com *source generation* — sem navegações) e `media/user/*` (imagens importadas,
  fotos de perfil e fotos de evolução). PINs e códigos de recuperação viajam como hash.
- Restauração: valida formato, versão (rejeita backups de versões mais novas), integridade (hash) e consistência referencial —
  inclusive que nenhuma linha aponte para dados de outro perfil — **antes** de tocar no banco; cria backup de segurança dos dados
  atuais; substitui os dados de todos os perfis em **uma transação**; extrai mídias em pasta temporária (proteção contra *zip slip*)
  e troca a pasta só após o commit; depois atualiza a biblioteca e recalcula os recordes de cada perfil. A tela de confirmação
  lista os perfis atuais e os do backup; depois de restaurar, a abertura do app recomeça (perfil, PIN, tema e cronômetro).
- Backups do formato 1 (antes dos perfis) continuam aceitos: são convertidos com as mesmas regras da migração `AddProfiles`
  (tudo vai para o "Perfil principal"). Os do formato 2 (perfis, antes do peso) restauram sem registros de peso;
  os do formato 3 (antes das metas), com experiência "não informada" e sem metas; os do formato 4 (antes da evolução corporal),
  sem medidas, fotos, composição nem observações; os do formato 5 (antes da atividade), sem atividade, importações e ligações
  com plataformas de saúde; os do formato 6 (antes da alimentação), sem alimentos, diário, refeições favoritas e água; os do
  formato 7 (antes dos recursos avançados), sem grupos, trocas de exercício, configuração das calculadoras e ciclos; os do
  formato 8 (antes da fase 7), com o Início padrão e sem lembretes. Uma ligação restaurada em outro aparelho fica inativa até ser refeita (o identificador da
  instalação não confere e as permissões do sistema não vão no backup). Cada fase que acrescenta dados ao backup sobe
  o `CurrentFormatVersion`, para que uma versão antiga do app recuse um backup que não saberia restaurar por inteiro.
  A criptografia opcional do backup com senha está prevista para antes da etapa 4.
- Salvamento em `Downloads/GymTrack` via MediaStore (sobrevive à desinstalação) ou compartilhamento pelo Android.

### Build Release
- Apenas `android-arm64` e `android-x64` (aparelhos atuais e emuladores).
- *Trimming* parcial; Domain/Application/Infrastructure e EF Core/Microsoft.Data.Sqlite marcados como raiz (`TrimmerRootAssembly`)
  porque o EF Core usa reflexão. `SQLitePCL.Batteries_V2.Init()` explícito.
- Sem permissão `INTERNET`; `allowBackup=false` (os dados não vão para a nuvem sem ação do usuário). O build **Debug** recebe
  `INTERNET` do próprio SDK do .NET para Android (o depurador precisa dela); confira o manifesto do Release em
  `obj/Release/net10.0-android/android/AndroidManifest.xml`.

### Ajustes de plataforma (Android)
- `Platforms/Android/HandlerCustomizations.cs`: oculta o sublinhado nativo de `Entry`, `Editor`, `Picker`, `DatePicker` e `SearchBar`
  quando o fundo é transparente (os campos já ficam dentro de um `Border` arredondado do design system).
- `Platforms/Android/EmulationQuirks.cs`: proteção para emuladores x86_64 **sem aceleração de hardware** (CPU emulada por
  software, QEMU TCG). Nesses ambientes `(int)float.NaN` resulta em `int.MaxValue`; o MAUI converte o tamanho mínimo não
  definido (NaN) de cada view nativa em pixels e todas as views ficavam com mínimo "infinito" (só o primeiro elemento de cada
  tela aparecia — o mesmo acontece com o template padrão do MAUI). A detecção roda uma vez na inicialização; em celulares
  reais (ARM64) e emuladores com aceleração nada é registrado.
- **Health Connect** (`Platforms/Android/HealthConnectProvider.cs`): API do sistema (Android 14+, `HealthConnectManager`),
  sem a biblioteca Jetpack (que conflitava com as dependências do MAUI). Permissões `android.permission.health.READ_*` no
  manifesto, pedidas pela tela do sistema só ao ligar; `READ_HEALTH_DATA_HISTORY` exige Android 15 ou 14 com a extensão 13.
  O Health Connect só mostra o pedido de permissões se o app tiver a tela de política de privacidade: `HealthPrivacyActivity`
  e o alias `ViewPermissionUsageActivity` (ação `VIEW_PERMISSION_USAGE`, categoria `HEALTH_PERMISSIONS`, protegido por
  `START_VIEW_PERMISSION_USAGE`), declarado **depois** da atividade. O `<queries>` do manifesto serve só para mostrar o nome
  dos apps de origem. Leituras só com o app aberto (o sistema não entrega dados em segundo plano sem outra permissão).

### Suporte a iOS

| Responsabilidade | Android | iOS |
|---|---|---|
| Cronômetro fora do app | Serviço em primeiro plano + notificação com contagem | Notificação local agendada para o término |
| Permissão de notificações | `POST_NOTIFICATIONS` (Android 13+) | `UNUserNotificationCenter` (`IosNotifications`) |
| Lembretes | `AlarmManager` inexato + `ReminderReceiver`; reagendados por `ReminderRescheduleReceiver` (`RECEIVE_BOOT_COMPLETED`) | `UNCalendarNotificationTrigger` (o sistema guarda os pendentes); **não compilado** neste ambiente |
| PDF e CSV dos relatórios | Como os outros CSV: `Downloads/GymTrack` ou compartilhamento | Como os outros CSV: Arquivos › GymTrack ou compartilhamento |
| Salvar backup/CSV no aparelho | MediaStore → `Downloads/GymTrack` | Pasta Documentos, visível em Arquivos › No meu iPhone › GymTrack |
| Pasta de dados | `FileSystem.AppDataDirectory`, `allowBackup=false` | `Library/GymTrack`, excluída do backup do iCloud |
| Ajustes visuais nativos | Sem sublinhado nos campos | Sem borda nos campos, barra "OK" no teclado numérico, busca sem fundo |
| Plataforma de saúde | Health Connect (Android 14+; 10–13 sem integração) | HealthKit **não implementado**: exige Mac com Xcode, conta Apple, entitlement e iPhone para testar (`UnavailableHealthDataProvider`) |

- **Projeto**: `net10.0-ios` entra automaticamente no macOS; no Windows é ativado por `GymTrackIncludeIos=true` (exige Mac pareado),
  para que o build Android não dependa de um Mac. iPhone, iOS 15+.
- **EF Core e AOT**: o iOS proíbe JIT e o SDK desliga `RuntimeFeature.IsDynamicCodeSupported` sem o interpretador Mono;
  nessa condição o EF Core recusa montar o modelo em tempo de execução. Por isso o projeto liga o interpretador
  (`UseInterpreter` no Debug; `MtouchInterpreter=-all` no Release — tudo compilado AOT, interpretador só para código dinâmico).
  Com o runtime CoreCLR previsto para o iOS no .NET 11, a saída será um modelo compilado do EF Core com consultas pré-compiladas.
- **Manifesto de privacidade** (`Platforms/iOS/PrivacyInfo.xcprivacy`) com as APIs de motivo obrigatório usadas pelo .NET
  (data de arquivos, tempo desde o boot, espaço em disco) e pelo `Preferences` (UserDefaults). Sem rastreamento nem coleta.
- **Áreas seguras**: no .NET 10 o `ContentPage` é "de borda a borda" por padrão; as telas que escondem as barras do Shell
  (treino, resumo e visualizador de imagem) usam `SafeAreaEdges="Container"` para não ficarem sob o notch, a ilha dinâmica,
  a barra de status ou o indicador de início (vale também para o Android 15+).
- **Suspensão**: ao perder o foco, a tela de treino grava na hora as edições ainda no atraso de 0,7 s (`OnAppDeactivated`),
  porque o iOS suspende o app logo depois.

## Testes

- **UnitTests**: regras de domínio (volume, 1RM, recordes, sugestão de carga, versionamento, rodízio, comparação, frequência,
  sessão/pausas, pré-preenchimento das séries), validação, formatação pt-BR (incluindo singular/plural), CSV e a troca para
  segundo plano (`Background`).
- **IntegrationTests**: app completo com SQLite em arquivo (DI real): migrações e seed, reabertura sem perda, restrições do banco,
  biblioteca, programas, versionamento, preservação do histórico ao trocar/arquivar/excluir programas e renomear exercícios,
  registro de séries, recuperação após "fechamento inesperado", pausas, recordes (detecção e recálculo), dashboard,
  backup/restauração (ida e volta, arquivos inválidos, adulterados, falha no meio da restauração e backups dos formatos 2 a 8
  de versões anteriores — inclusive os do antigo app para computador —, simulados a partir de um backup atual, que restauram
  só com o que trazem), dados de exemplo e CSV.
  Peso (`BodyMeasurementTests`): registro, correção e exclusão com horário local ↔ UTC, mensagens em kg e lb, último registro
  do dia nos gráficos, períodos, peso inicial do perfil, isolamento entre perfis, registros importados (não editáveis, sem
  duplicidade), restrições do banco, CSV e pesagens de exemplo.
  Perfis (`ProfileTests`): isolamento entre perfis, recusa de gravações em outro perfil, cobertura de toda entidade pessoal por
  filtro, backup e exclusão, troca com treino em andamento, PIN (hash, bloqueio e recuperação), exclusão e backup com vários
  perfis, inclusive o peso. Migração (`ProfileMigrationTests`): um banco real da versão 1 (`Fixtures/v1.zip`) e um backup do formato 1 chegam
  aos mesmos dados, cinco anos de histórico migram em tempo razoável e a atualização que falha preserva a cópia anterior.
  Detalhes do perfil (`ProfileDetailsTests`, `ProfileRulesTests`): unidade escolhida na criação e na edição, experiência e
  objetivo válidos, metas pessoais (validação, faixas, não copiadas a um perfil novo), resumo do perfil ativo e backup com
  experiência e metas (restauração recusa metas fora da faixa).
  Evolução corporal (`BodyEvolutionTests`, `WeightTrendTests`): fórmula da tendência com intervalos irregulares, média móvel,
  janelas e período anterior, composição informada × calculada, observações e validações (kg e lb), medidas por local (correção,
  troca de data, conflito, comparação, isolamento entre perfis), fotos (arquivo gravado e apagado, comparação, exclusão de perfil),
  backup com medidas, fotos e composição (e recusa de linhas inconsistentes) e a migração `AddBodyEvolution` preservando os pesos.
  Atividade e saúde (`ActivityTests`, com uma plataforma de saúde falsa em `HealthFakes.cs` — só nos testes): valor digitado
  vence o importado sem alterá-lo, atualização que importa uma vez, espelha os 30 dias e espera 15 min entre as automáticas,
  recuperação depois de semanas sem abrir, permissão retirada ou leitura que falha sem apagar nada, histórico que exige a sua
  permissão e só acrescenta, cota de leituras, sincronização fixada no perfil de origem, um perfil por aparelho e ligação
  restaurada que espera o aparelho, desligar com ou sem apagar, CSV (reimportar atualiza, registro, exclusão), importados só
  leitura, atividades digitadas (validação e treino no mesmo horário), backup do formato 6 (ida e volta e recusa de linhas
  inconsistentes), exclusão de perfil, dados de exemplo e plataforma indisponível nunca lida. Nos testes de unidade
  (`ActivityRulesTests`): política de fontes, médias e metas, validação do dia, CSV no formato do Excel pt-BR e em inglês,
  linhas inválidas, CSV exportado lido de volta, blocos de sincronização e textos.
  Alimentação e energia (`NutritionTests`): alimento personalizado (validação, nome repetido, valores impossíveis), registro
  com quantidades fracionadas, snapshot que não muda ao corrigir o alimento (e muda quando pedido), arquivar o que tem registro e
  excluir o que não tem, refeições copiadas, favoritas e reutilizadas, metas × consumo, água (registro, correção, exclusão e
  histórico), balanço energético sem dupla contagem, isolamento entre perfis, backup do formato 7 (ida e volta e recusa de linhas
  inconsistentes), exclusão de perfil, dados de exemplo e CSV. Nos testes de unidade: `NutritionRulesTests` (quantidades
  fracionadas, somas sem arredondamento acumulado, nutriente não informado, metas, água), `EnergyRulesTests` (Mifflin–St Jeor,
  energia registrada usada sozinha, METs, passos sem contar duas vezes, sobreposição entre fontes, saldo, peso do dia, média) e
  `NutritionTextTests` (traço para nutriente não informado, metas, água, saldo com sinal e o que falta para estimar).
  Inteligência de treinamento (`TrainingIntelligenceTests`): estimativa e ordem das fichas a partir de treinos com RIR,
  isolamento entre perfis, tendência e observação da sugestão após 6 sessões sem progresso e redução da carga após duas
  sessões abaixo da faixa. Nos testes de unidade: `MuscleRecoveryCalculatorTests` (queda com o tempo, secundários com metade,
  esforço, capacidade pessoal, aquecimento e cardio fora, semana e média anterior, listas sem repetição e prontidão das
  fichas), `PlateauDetectionCalculatorTests` (nunca com poucas sessões, progressão, estagnação, queda, assistido e
  indicadores), `DeloadRecommendationCalculatorTests` (histórico mínimo, cada sinal e os níveis), `SmartProgressionTests`
  (resultado idêntico ao anterior sem dados novos, redução só com duas sessões, RIR e observação da tendência) e
  `TrainingTextTests`.
  Recursos avançados (`AdvancedTrainingTests.cs`): grupos normalizados na ficha com o descanso da rodada e nova versão ao
  separar numa ficha usada; grupos copiados para o treino, juntar, separar, mover e remover só na sessão; histórico e CSV
  lendo o snapshot; troca antes de qualquer série (no lugar, ficha intacta, recordes do exercício feito) e depois de séries
  concluídas (item novo com as que faltam), voltar ao planejado, trocas que melhoram as sugestões seguintes, regras (já no
  treino, arquivado, tudo concluído, treino finalizado) e exercício citado só como planejado arquivado, não apagado;
  aquecimento aplicado antes das séries de trabalho, substituído ao aplicar de novo e bloqueado depois de uma série concluída,
  descanso do aquecimento; configuração das calculadoras validada, guardada em kg e por perfil; ciclos (datas, posição,
  calendário, treinos por semana e fase, programa associado sem ativar, alteração das fases, encerrar e retomar,
  sobreposição, validação, programa apagado, isolamento entre perfis), backup do formato 8 (ida e volta e recusa de linhas
  inconsistentes) e dados de exemplo. Nos testes de unidade: `ExerciseGroupingTests`, `GroupSequenceTests`,
  `SubstitutionRankerTests`, `WarmupTests`, `PlateCalculatorTests` (100 kg na barra de 20 kg = 25 + 15 de cada lado),
  `LoadingSettingsTests`, `CyclePlannerTests` e `GroupedTemplateTests`.
  Início, relatórios e lembretes: `HomeTests` (Início padrão sem calcular cartões escondidos, cartões visíveis com os dados
  de hoje e vazio quando nada foi registrado, layout por perfil e validado, backup do formato 9 com layout e lembretes, que
  saem com o perfil, e recusa de layouts e lembretes inválidos), `ReportTests` (mês parcial comparado com os mesmos dias,
  documento e CSV com os mesmos números, semana do perfil e meses do ano, navegação e outros perfis fora), `ReportPdfTests`
  (PDF bem formado com fontes embutidas, texto e marcação; subconjunto da fonte com ids, componentes e somas de verificação;
  período sem dados numa página; quebra de linha dentro da largura) e `ReminderTests` (padrões desligados e gravados só ao
  mudar; plano de todos os perfis, texto genérico com PIN e o que já foi feito hoje; limite com a água nas vagas que
  sobram). Nos testes de unidade: `DashboardLayoutTests`, `HomeTextTests`, `ReminderRulesTests`, `ReminderTextTests`,
  `ReportPeriodsTests`, `ReportTextTests` e `AccessibilityTextTests` (descrições dos gráficos e do calendário, nomes falados
  das setas, séries e dias).
  Sincronização: `SyncDocumentTests` usa dois apps de teste, cada um com o seu banco, como dois aparelhos da mesma conta. Cobre:
  - todos os tipos de documento chegam e os dois geram os mesmos nomes e hashes;
  - aplicar de novo não muda nada;
  - a biblioteca é ligada pela chave;
  - os recordes são recalculados;
  - PIN, foto e preferências do aparelho não saem;
  - treino em andamento, exemplo e plataforma de saúde ficam no aparelho;
  - excluir o que o outro usa arquiva, e os dois voltam a ficar iguais;
  - excluir um programa preserva os treinos;
  - versões e programas ativos criados offline nos dois aparelhos;
  - chave natural;
  - referência que ainda não chegou e biblioteca mais antiga ficam para depois;
  - documentos inválidos são recusados um a um;
  - grupos não normalizados são recusados;
  - conflito com outro perfil do aparelho;
  - texto igual em qualquer idioma.

  Nos testes de unidade, `SyncTests` cobre:
  - relógio híbrido (relógio do celular voltando, carimbo de outro aparelho, estouro do contador);
  - nomes e referências;
  - regras de junção, com uma simulação de dois aparelhos convergindo;
  - chave da conta (valor conhecido, erros de digitação e verificação);
  - HKDF com o vetor do RFC 5869 e valores fixos calculados de forma independente;
  - envelope (ida e volta, conteúdo invisível, adulteração, outra conta ou outro documento, limites).

  Motor da sincronização (S3): `SyncEngineTests` liga dois apps de teste a um servidor em memória com as regras do real. Cobre:
  - ligar e entrar com a chave, nos dois modos de junção;
  - a edição mais recente vencendo em qualquer ordem, e o carimbo dado ao sair do app;
  - exclusões, e o que é usado no outro aparelho voltando arquivado;
  - referência que chega depois e versão de ficha sincronizada contando como usada;
  - conta excluída, conta recriada e aparelho tirado da lista entrando de novo;
  - uma conta por perfil, chave errada e sem rede;
  - chave, token e conteúdo nunca em claro no banco ou no servidor;
  - backup restaurado, perfil excluído, falhas de rede com espera crescente e conta cheia;
  - documento de app mais novo e envelope corrompido.

  `SyncServerTests` repete o essencial com o cliente HTTP do app e o servidor real sobre um PostgreSQL de teste (precisa de
  `GYMTRACK_TEST_PG`): troca completa entre dois aparelhos, chave errada, aparelho tirado da lista, conta excluída e conta
  cheia. `SyncApiClientTests` confere a leitura de cada resposta do servidor. Nos testes de unidade,
  `SyncEngineRulesTests` cobre a agenda, a espera, a detecção, a decisão por modo, o endereço do servidor, o nome cifrado do
  aparelho, o cofre e os textos da tela.

## Pontos de extensão (preparados)

- `IUnitOfWorkFactory`/repositórios isolam o EF Core.
- A sincronização entre aparelhos (docs/sincronizacao.md) tem os documentos, a cifra e a aplicação (S1), o servidor (S2) e o
  motor e a tela do app (S3); falta publicar o servidor (S4). O motor usa só `ISyncDocumentStore`, `SyncEnvelope` e
  `ISyncApiClient`. Um tipo de dado novo entra como `SyncDocKind` depois dos tipos que ele referencia (o número do enum não é
  gravado), com documento, leitura, aplicação e testes.
- `IRestTimerPlatform`, `IFileExporter`, `IHealthDataProvider` e `IReminderPlatform` têm implementações para Android e iOS; não há versão
  genérica de reserva (o `MauiProgram` dá erro de compilação em outro alvo). O app é só para celular.
- `ExerciseMedia` preparado para GIF/vídeo; `ProfileSettings`, `DeviceSettings` e o schema aceitam novas colunas via migrações.
- Perfis com `ProfileId` em toda tabela pessoal: dados novos entram como tabelas pessoais (`IProfileOwned`), já cobertas por
  filtro, backup e exclusão, como o peso (`BodyMeasurements`) entrou na etapa 2, as medidas e fotos na fase 2, a atividade
  (`DailyHealthValues`, `ActivitySessions`, `ImportBatches`, `HealthConnections`) na fase 3 e a alimentação e a água
  (`ProfileFoodStates`, `FoodEntries`, `FavoriteMeals`, `FavoriteMealItems`, `WaterEntries`) na fase 4, os ciclos
  (`TrainingCycles`, `TrainingCyclePhases`) na fase 6 e os lembretes (`Reminders`) na fase 7.
- Biblioteca de alimentos: `Foods` com `OwnerProfileId` nulo e `SeedKey` já aceita itens versionados, como a biblioteca de
  exercícios (seeder por `SeedKey`, sem tocar na camada pessoal). Falta só a fonte de dados com licença compatível.
  Micronutrientes: colunas anuláveis novas em `Foods` e `FoodEntries` e um valor novo em `Nutrient`.
- `DataSource`, `ExternalId` e o índice único por origem garantem as importações sem dupla contagem (reimportar o mesmo
  registro atualiza, não duplica). HealthKit: implementar `IHealthDataProvider` em `Platforms/iOS` e registrá-lo no lugar do
  provedor indisponível (veja docs/integracoes-saude.md); as regras de sincronização já são as mesmas.
