# Arquitetura do GymTrack

## Visão geral

Clean Architecture em quatro projetos, com dependências apontando para dentro:

```
GymTrack.Mobile ──► GymTrack.Infrastructure ──► GymTrack.Application ──► GymTrack.Domain
      │                                               ▲
      └───────────────────────────────────────────────┘ (ViewModels usam apenas serviços de aplicação)
```

| Projeto | Responsabilidade | Depende de |
|---|---|---|
| **Domain** (`net10.0`) | Entidades, enums e regras de negócio puras e testáveis: `VolumeCalculator`, `OneRepMaxCalculator`, `PersonalRecordCalculator`, `LoadSuggestionCalculator`, `TemplateVersioningPolicy`, `NextTemplateSuggester`, `PerformanceComparer`, `ProgressCalculator`, `FrequencyCalculator`, máquina de estados da sessão (pausar/retomar/finalizar). | — |
| **Application** (`net10.0`) | Casos de uso (serviços), contratos de persistência (`IUnitOfWork`, repositórios), `IBackupService`, `IMediaStorage`, `IClock`, validação com mensagens em pt-BR, DTOs e textos/formatadores (`Labels`). | Domain |
| **Infrastructure** (`net10.0`) | EF Core 10 + SQLite (`GymTrackDbContext`, migrações, repositórios, unidade de trabalho), inicializador do banco (WAL + backup antes de migrar), seed da biblioteca de exercícios (JSON embutido), armazenamento de mídia em disco, backup/restauração. | Application |
| **Mobile** (`net10.0-android`, `net10.0-ios`) | .NET MAUI: Shell com 5 abas, páginas XAML com bindings compilados, ViewModels (CommunityToolkit.Mvvm), design system, serviços de plataforma (cronômetro, exportação de arquivos, compartilhamento, seletor de fotos, permissões). | Infrastructure (composição) |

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

### Recordes pessoais como dado derivado
`PersonalRecordCalculator` percorre o histórico em ordem cronológica e produz a linha do tempo de recordes
(maior carga, maior 1RM estimado — Epley até 12 repetições —, maior volume na sessão, mais repetições por carga,
mais repetições/duração/distância conforme o tipo). A tabela `PersonalRecords` guarda apenas as marcas atuais e
o valor anterior, e é **recalculada** ao finalizar, corrigir ou excluir sessões e após restaurar backups.
Séries de aquecimento não contam para recordes; empates não geram recorde; a primeira marca de um exercício não é "celebrada".

### Regras de volume e métricas
- Volume = Σ (carga × repetições) das séries **concluídas** (regra da especificação), apenas para exercícios com carga externa.
- Peso corporal + carga: considera somente a carga adicional (o peso corporal ainda não é registrado).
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
  ícones Material Design Icons (subconjunto de 97 glifos, 12 KB), gráficos LiveCharts2, heatmap desenhado com `GraphicsView`.
- Tema dourado com modo escuro (padrão) e claro. No claro, texto e ícones dourados usam um tom escuro (`LightAccentText`,
  contraste ≥ 4,5:1 sobre o branco) e gráficos/heatmap usam `LightChartAccent`. Cores usadas em código ficam em
  `Helpers/Palette` (espelho de `Colors.xaml`). O tema escolhido também fica em `Preferences` para a primeira tela já abrir
  com ele. No Android, `SystemBars` ajusta as barras do sistema a cada troca de tema e `values`/`values-night` definem o
  destaque nativo (cursor, calendário); no iOS, a cor de destaque da janela é um dourado dinâmico (claro/escuro).
- Interface pensada para uma mão: alvos de toque ≥ 44 dp, botão de conclusão de série à direita, campos numéricos com seleção total ao focar,
  cronômetro fixo na parte inferior, tela mantida ligada durante o treino.

### Imagens dos exercícios
- Todas as mídias ficam em disco (`AppData/media`): `bundled/` (copiadas do pacote na primeira execução de cada versão) e `user/` (importadas).
- Não foram encontradas imagens de execução com licença verificável para os 101 exercícios, então cada exercício usa um
  **placeholder identificado** do seu grupo muscular (arte própria, selo "PLACEHOLDER"). Nenhuma imagem de terceiros, hotlink ou atribuição inventada.
- **Substituição futura**: coloque os arquivos em `src/GymTrack.Mobile/Resources/Raw/media/bundled/exercises/` e registre cada um em
  `src/GymTrack.Infrastructure/Seed/media-manifest.json` (com licença, autor e fonte reais), incrementando `version`.
  O seeder atualiza os registros sem sobrescrever imagens escolhidas pelo usuário.
- O usuário pode importar fotos da galeria (seletor do sistema, sem permissão de armazenamento; redimensionadas para 1600 px, com rotação EXIF).
- `ExerciseMedia.MediaType` já prevê GIF e vídeo.

### Backup
- `.zip` com `manifest.json` (formato, versão, versão do app/schema, SHA-256 dos dados), `data.json` (todas as tabelas,
  serializadas com *source generation* — sem navegações) e `media/user/*`.
- Restauração: valida formato, versão (rejeita backups de versões mais novas), integridade (hash) e consistência referencial
  **antes** de tocar no banco; cria backup de segurança dos dados atuais; substitui tudo em **uma transação**;
  extrai mídias em pasta temporária (proteção contra *zip slip*) e troca a pasta só após o commit; depois atualiza a biblioteca e recalcula recordes.
- Salvamento em `Downloads/GymTrack` via MediaStore (sobrevive à desinstalação) ou compartilhamento pelo Android.

### Build Release
- Apenas `android-arm64` e `android-x64` (aparelhos atuais e emuladores).
- *Trimming* parcial; Domain/Application/Infrastructure e EF Core/Microsoft.Data.Sqlite marcados como raiz (`TrimmerRootAssembly`)
  porque o EF Core usa reflexão. `SQLitePCL.Batteries_V2.Init()` explícito.
- Sem permissão `INTERNET`; `allowBackup=false` (os dados não vão para a nuvem sem ação do usuário).

### Ajustes de plataforma (Android)
- `Platforms/Android/HandlerCustomizations.cs`: oculta o sublinhado nativo de `Entry`, `Editor`, `Picker`, `DatePicker` e `SearchBar`
  quando o fundo é transparente (os campos já ficam dentro de um `Border` arredondado do design system).
- `Platforms/Android/EmulationQuirks.cs`: proteção para emuladores x86_64 **sem aceleração de hardware** (CPU emulada por
  software, QEMU TCG). Nesses ambientes `(int)float.NaN` resulta em `int.MaxValue`; o MAUI converte o tamanho mínimo não
  definido (NaN) de cada view nativa em pixels e todas as views ficavam com mínimo "infinito" (só o primeiro elemento de cada
  tela aparecia — o mesmo acontece com o template padrão do MAUI). A detecção roda uma vez na inicialização; em celulares
  reais (ARM64) e emuladores com aceleração nada é registrado.

### Suporte a iOS

| Responsabilidade | Android | iOS |
|---|---|---|
| Cronômetro fora do app | Serviço em primeiro plano + notificação com contagem | Notificação local agendada para o término |
| Permissão de notificações | `POST_NOTIFICATIONS` (Android 13+) | `UNUserNotificationCenter` (`IosNotifications`) |
| Salvar backup/CSV no aparelho | MediaStore → `Downloads/GymTrack` | Pasta Documentos, visível em Arquivos › No meu iPhone › GymTrack |
| Pasta de dados | `FileSystem.AppDataDirectory`, `allowBackup=false` | `Library/GymTrack`, excluída do backup do iCloud |
| Ajustes visuais nativos | Sem sublinhado nos campos | Sem borda nos campos, barra "OK" no teclado numérico, busca sem fundo |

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
  backup/restauração (ida e volta, arquivos inválidos, adulterados e falha no meio da restauração), dados de exemplo e CSV.

## Pontos de extensão (preparados)

- `IUnitOfWorkFactory`/repositórios isolam o EF Core — um backend ASP.NET Core ou sincronização pode ser adicionado como outra implementação.
- GUIDs v7, `CreatedAt/UpdatedAt` e backup completo em JSON facilitam sincronização com Google Drive.
- `IRestTimerPlatform`, `IFileExporter` têm implementações para Android e iOS e versões nulas para outras plataformas
  (Windows/Mac Catalyst: adicionar o TFM e implementar as duas interfaces).
- `ExerciseMedia` preparado para GIF/vídeo; `UserSettings` e o schema aceitam novas colunas via migrações.
