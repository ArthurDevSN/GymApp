# Arquitetura do GymTrack

## Visão geral

Clean Architecture com dependências apontando para dentro; dois apps (celular e computador) sobre o mesmo núcleo:

```
GymTrack.Mobile  ──┐
                   ├──► GymTrack.Infrastructure ──► GymTrack.Application ──► GymTrack.Domain
GymTrack.Desktop ──┘                                      ▲
      │                                                   │
      └───────────────────────────────────────────────────┘ (ViewModels usam apenas serviços de aplicação)
```

| Projeto | Responsabilidade | Depende de |
|---|---|---|
| **Domain** (`net10.0`) | Entidades, enums e regras de negócio puras e testáveis: `VolumeCalculator`, `OneRepMaxCalculator`, `PersonalRecordCalculator`, `LoadSuggestionCalculator`, `TemplateVersioningPolicy`, `NextTemplateSuggester`, `PerformanceComparer`, `ProgressCalculator`, `FrequencyCalculator`, máquina de estados da sessão (pausar/retomar/finalizar). | — |
| **Application** (`net10.0`) | Casos de uso (serviços), contratos de persistência (`IUnitOfWork`, repositórios), `IBackupService`, `IMediaStorage`, `IClock`, validação com mensagens em pt-BR, DTOs e textos/formatadores (`Labels`). | Domain |
| **Infrastructure** (`net10.0`) | EF Core 10 + SQLite (`GymTrackDbContext`, migrações, repositórios, unidade de trabalho), inicializador do banco (WAL + backup antes de migrar), seed da biblioteca de exercícios (JSON embutido), armazenamento de mídia em disco, backup/restauração. | Application |
| **Mobile** (`net10.0-android`, `net10.0-ios`) | .NET MAUI: Shell com 5 abas, páginas XAML com bindings compilados, ViewModels (CommunityToolkit.Mvvm), design system, serviços de plataforma (cronômetro, exportação de arquivos, compartilhamento, seletor de fotos, permissões). | Infrastructure (composição) |
| **Desktop** (`net10.0`) | Avalonia UI 12 para Windows, macOS e Linux: menu lateral, telas desenhadas para mouse e teclado, ViewModels adaptados dos do celular, serviços de computador (janelas de arquivo, aviso sonoro, notificações). | Infrastructure (composição) |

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
Várias pessoas podem usar o mesmo aparelho ou computador, cada uma com os próprios dados, sem login nem internet.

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
- **Troca de perfil na interface** (`ProfileFlow`, um em cada app): grava o que está pendente, confirma se uma ficha aberta tem
  alterações não salvas e se há treino em andamento (que será pausado), pede o PIN e abre o Início do outro perfil com o tema
  e o cronômetro dele. No celular, as telas de abertura (`StartPage`, criar, escolher, PIN) ficam fora do Shell e um novo
  `AppShell` é montado ao entrar no perfil; no computador, a tela de abertura ocupa a janela sem o menu lateral e, ao entrar,
  as pilhas de navegação são fechadas e o Início é aberto. O perfil em uso aparece no Início (celular) e no alto do menu
  lateral, com um menu de troca (computador).
- **Exclusão** (`ProfileService.DeleteAsync`): definitiva e sem cópia oculta. A tela oferece fazer um backup antes, mostra o que
  será apagado e pede o nome digitado e o PIN, se houver. O último perfil não pode ser excluído. Apaga todas as linhas e
  arquivos do perfil (fotos e imagens importadas) e mantém os dos outros.
- **Dados de exemplo** (`SampleDataService`): ficam num **perfil de exemplo próprio**, criado sem trocar de perfil (a tela
  oferece entrar nele) e removido por inteiro; o perfil de exemplo não usa PIN.
- **Atualização do banco que falha**: se a migração falhar ou não passar na verificação (chaves estrangeiras, integridade e a
  mesma quantidade de linhas em cada tabela que já existia), o app não abre o banco — nem nas aberturas seguintes — e a tela
  inicial oferece restaurar a cópia feita antes da atualização (veja DATABASE.md).

### Corpo e peso
- **Dados** (`BodyMeasurement`, tabela pessoal `BodyMeasurements`): uma linha por medição, com peso (kg) e gordura corporal (%)
  opcionais, momento em UTC e o dia local (`MeasuredOn`), **origem** (`DataSource`: manual, arquivo, Health Connect, HealthKit;
  Samsung reservado), identificador externo e nome da origem. O índice único por perfil + origem + identificador externo
  impede que um registro importado entre duas vezes; os importados não são editáveis, só excluíveis.
- **Regras** (`BodyMeasurementService`): peso obrigatório no registro, de 20 a 400 kg ou de 45 a 880 lb (conferido na unidade
  das preferências), gordura de 2% a 75%, data e hora locais convertidas para UTC (`IClock.ToUtc`) e nunca no futuro.
  O peso é gravado em kg com 4 casas (ida e volta em lb sem desvio) e exibido na unidade das preferências.
- **Evolução › Corpo** (`GetProgressAsync`): o mesmo período da Evolução de treino; gráficos e resumos usam o **último registro de
  cada dia** (`BodyMetrics.DailyLast`); variação = último dia − primeiro dia do período (só com dois dias ou mais); último peso e
  última gordura independem do período. Telas: segmento Corpo em Evolução, registro/correção (`WeightEntryPage`) e histórico
  por mês com a variação em relação ao registro anterior (`WeightHistoryPage`), nos dois apps.
- **Peso inicial**: ao criar um perfil, o peso informado (opcional) vira o primeiro registro, na mesma gravação do perfil; na
  edição do perfil o peso não é um campo, e sim o último registro com o botão "Registrar".
- Entra no backup (formato 3), na exclusão de perfil, nos dados de exemplo (16 pesagens em 8 semanas, 4 com gordura) e no
  CSV de peso. Uma coluna por métrica em vez de linhas "tipo + valor": a correção manual não precisa manter pares de linhas.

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
- **94 exercícios têm imagem de execução** em `src/GymTrack.Mobile/Resources/Raw/media/bundled/exercises/` (1200×900, figura
  centralizada numa área segura de 840×740 para caber nos recortes quadrados e 3:2 das telas; duas cores, tinta `#26211B` sobre `#F8F4EC`):
  77 ilustrações do Everkinetic (CC BY-SA 4.0) em PNG de 16 cores e 17 fotos/ilustrações do Wikimedia Commons em JPEG.
  Todas são adaptações redistribuídas sob a licença do original; autor, licença, link e alterações de cada uma estão em
  `docs/licenses/imagens-exercicios.md` e no manifesto. Nada é carregado da internet (sem hotlink).
- **75 dessas ilustrações também têm GIF animado** (`<nome>.gif` ao lado do PNG, campo `animation` do manifesto): os dois quadros
  que o Everkinetic publica para o exercício (relaxamento e contração), com o mesmo recorte, alternados a cada 1 s. Gerados por
  `tools/gifs-everkinetic.py`. O GIF aparece animado só nas telas de destaque — detalhe do exercício e ampliação (aberta também
  pela miniatura no treino) —, via `MediaImage.Animated` (celular, `Image` com `IsAnimationPlaying`) e `MediaImage.Animation`
  (computador, controles `AnimatedImage`/`ZoomImage`, porque o Avalonia não anima GIFs). Listas, fichas e histórico continuam
  com o PNG, mais leve. A animação é achada pelo caminho da imagem estática (`ExerciseLibrarySeeder.AnimationFor`), então
  snapshots de sessões (que guardam o PNG) não mudam. Sem animação: as 17 fotos do Commons, a remada unilateral (o outro quadro é
  de outro movimento) e a prancha lateral (isometria).
- Os **7 exercícios restantes** (barra fixa assistida, remada na máquina, elevação lateral na polia, face pull, agachamento goblet,
  elevação pélvica e rosca de punho inversa) usam o **placeholder identificado** do grupo muscular (arte própria, selo "PLACEHOLDER"),
  porque não houve imagem livre verificável que mostrasse exatamente o exercício.
- **Incluir ou trocar uma imagem**: coloque o arquivo na pasta acima, registre-o em `src/GymTrack.Infrastructure/Seed/media-manifest.json`
  (licença, autor e fonte reais), atualize `docs/licenses/imagens-exercicios.md` e incremente `version` do manifesto e
  `BundledMediaRevision` nos dois `AppStartup`. O seeder atualiza os registros sem sobrescrever imagens escolhidas pelo usuário,
  e o app de computador embute a mesma pasta (`GymTrack.Desktop.csproj`).
- A legenda mostra "licença · autor"; ao ampliar, a legenda inclui o link do original.
- O usuário pode importar fotos da galeria (seletor do sistema, sem permissão de armazenamento; redimensionadas para 1600 px, com rotação EXIF).
- `ExerciseMedia.MediaType` já prevê GIF e vídeo (os GIFs da biblioteca não são registros próprios: acompanham a imagem pelo manifesto).

### Backup
- `.zip` com **todos os perfis** (formato 3): `manifest.json` (formato, versão, versão do app/schema, perfis, SHA-256 dos dados),
  `data.json` (todas as tabelas, serializadas com *source generation* — sem navegações) e `media/user/*` (imagens importadas e
  fotos de perfil). PINs e códigos de recuperação viajam como hash.
- Restauração: valida formato, versão (rejeita backups de versões mais novas), integridade (hash) e consistência referencial —
  inclusive que nenhuma linha aponte para dados de outro perfil — **antes** de tocar no banco; cria backup de segurança dos dados
  atuais; substitui os dados de todos os perfis em **uma transação**; extrai mídias em pasta temporária (proteção contra *zip slip*)
  e troca a pasta só após o commit; depois atualiza a biblioteca e recalcula os recordes de cada perfil. A tela de confirmação
  lista os perfis atuais e os do backup; depois de restaurar, a abertura do app recomeça (perfil, PIN, tema e cronômetro).
- Backups do formato 1 (antes dos perfis) continuam aceitos: são convertidos com as mesmas regras da migração `AddProfiles`
  (tudo vai para o "Perfil principal"). Os do formato 2 (perfis, antes do peso) restauram sem registros de peso.
  A criptografia opcional do backup com senha está prevista para antes da etapa 4.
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

### Versão para computador (Avalonia)

O .NET MAUI não tem Linux e o backend Avalonia para MAUI ainda é prévia, então o app de computador é um projeto Avalonia
próprio que reaproveita Domain/Application/Infrastructure sem mudanças. O banco, as migrações, o seed, as regras e o
formato do backup são os mesmos: um backup do celular restaura no computador e vice-versa.

- **ViewModels**: copiados do celular e adaptados (imagens `Bitmap`, cores `IBrush`, `DispatcherTimer` do Avalonia).
  Para mudar pouco, o projeto tem "calços" com os nomes das APIs do MAUI: `MainThread`, `Preferences` (JSON na pasta de dados),
  `Keyboard` e `IQueryAttributable`. Regra de negócio continua só em Domain/Application.
- **Navegação** (`Services/NavigationService.cs`): uma pilha por seção do menu lateral, com as rotas do Shell
  (`Pagina`, `..`, `../Pagina`, `//secao`) e `//secao/Pagina`. O treino em andamento sempre abre em `//home/SessionPage`,
  então concluir ou descartar com `//home` fecha o fluxo inteiro. Telas com alterações não salvas são consultadas
  (`ConfirmLeaveAsync`) antes de saírem da pilha e antes de fechar a janela.
- **Diálogos** (`DialogService`): sobreposição dentro da janela (alerta, confirmação, escolha e pergunta), com fila e Esc.
- **Perfis** (`Services/ProfileFlow.cs`): sem perfil ativo, a janela mostra só a tela de abertura (`ProfileFlow.Gate`: abrir o
  banco, criar o primeiro perfil, escolher o perfil ou digitar o PIN), fora das pilhas de navegação e sem o menu lateral.
  O PIN é digitado num campo mascarado (Enter entra). O perfil em uso fica no alto do menu lateral, com um menu para trocar de
  perfil, editar o seu ou abrir a lista; Esc, Alt+← e Ctrl+S também funcionam nas telas de abertura.
- **Fechar a janela**: grava as edições ainda no atraso de 0,7 s do treino (`FlushPendingAsync`) e pergunta sobre fichas
  não salvas; o treino em andamento continua salvo e é retomado na próxima abertura (mesma recuperação do celular).
- **Visual**: as cores de `Styles/Colors.axaml` repetem as do celular (escuro e claro) e `Helpers/Palette` as repete para
  gráficos; classes de estilo em `Styles/Controls.axaml`. `Icons.cs` e a fonte MDI são **as mesmas do celular** (arquivos
  ligados ao projeto), então um ícone novo continua exigindo regerar o subconjunto da fonte. Gráficos com
  LiveCharts2 para Avalonia; mapa de calor desenhado em código (`Controls/HeatmapView.cs`).
- **Arquivos**: backup, CSV e imagens usam as janelas nativas do sistema (`StorageProvider`). Ao exportar, o app pergunta
  primeiro onde salvar e só então gera o arquivo. Imagens escolhidas são giradas conforme o EXIF e reduzidas a 1600 px.
- **Aviso do descanso** (`Services/RestAlerts.cs`): bipe sintetizado pelo próprio app (sem arquivo de áudio de terceiros);
  com a janela em segundo plano, `notify-send` (Linux), `osascript` (macOS) e `FlashWindowEx` (Windows).
- **Dados**: `%LOCALAPPDATA%\GymTrack`, `~/Library/Application Support/GymTrack` ou `~/.local/share/GymTrack`
  (`GYMTRACK_DATA_DIR` troca a pasta). Placeholders próprios embutidos (`Resources/media/bundled`, texto sem
  menção à galeria do celular) e as mesmas imagens de exercícios do celular (vinculadas no `.csproj`), copiados para a pasta de mídia
  na primeira execução.
- **Pacotes** (`tools/publish-desktop.sh`): autocontidos, sem *trimming* (o EF Core usa reflexão). Windows e Linux em
  arquivo único; macOS em `.app` (Info.plist e ícone em `Packaging/`) com assinatura ad hoc gerada pelo SDK — sem
  notarização, que exige a conta paga da Apple. Licenças e avisos de terceiros vão na pasta `licencas/` de cada pacote.

## Testes

- **UnitTests**: regras de domínio (volume, 1RM, recordes, sugestão de carga, versionamento, rodízio, comparação, frequência,
  sessão/pausas, pré-preenchimento das séries), validação, formatação pt-BR (incluindo singular/plural), CSV e a troca para
  segundo plano (`Background`).
- **IntegrationTests**: app completo com SQLite em arquivo (DI real): migrações e seed, reabertura sem perda, restrições do banco,
  biblioteca, programas, versionamento, preservação do histórico ao trocar/arquivar/excluir programas e renomear exercícios,
  registro de séries, recuperação após "fechamento inesperado", pausas, recordes (detecção e recálculo), dashboard,
  backup/restauração (ida e volta, arquivos inválidos, adulterados e falha no meio da restauração), dados de exemplo e CSV.
  Peso (`BodyMeasurementTests`): registro, correção e exclusão com horário local ↔ UTC, mensagens em kg e lb, último registro
  do dia nos gráficos, períodos, peso inicial do perfil, isolamento entre perfis, registros importados (não editáveis, sem
  duplicidade), restrições do banco, CSV e pesagens de exemplo.
  Perfis (`ProfileTests`): isolamento entre perfis, recusa de gravações em outro perfil, cobertura de toda entidade pessoal por
  filtro, backup e exclusão, troca com treino em andamento, PIN (hash, bloqueio e recuperação), exclusão e backup com vários
  perfis, inclusive o peso. Migração (`ProfileMigrationTests`): um banco real da versão 1 (`Fixtures/v1.zip`) e um backup do formato 1 chegam
  aos mesmos dados, cinco anos de histórico migram em tempo razoável e a atualização que falha preserva a cópia anterior.
- **Desktop.Tests**: o app de computador real (mesmo `App.axaml`, DI e SQLite) renderizado sem janela (Avalonia Headless):
  cria o primeiro perfil pela tela de abertura, percorre todas as telas com dados de exemplo (no perfil de exemplo), as de peso
  (Evolução › Corpo, histórico, registro e correção) e as de perfis (menu de troca, lista, edição com PIN e exclusão,
  desbloqueio, telas de abertura) nos temas escuro e claro e falha com erro de binding, exceção registrada ou alerta de erro;
  executa um treino completo (série, descanso, diálogo, resumo); valida
  as rotas da navegação, a troca de perfil com treino em andamento e com PIN, registrar, corrigir e excluir um peso pelas telas,
  o peso inicial de um perfil novo, e que fechar a janela grava séries recém-digitadas e pergunta sobre fichas não salvas.
  `GYMTRACK_SCREENSHOTS=pasta` salva as imagens.

## Pontos de extensão (preparados)

- `IUnitOfWorkFactory`/repositórios isolam o EF Core — um backend ASP.NET Core ou sincronização pode ser adicionado como outra implementação.
- GUIDs v7, `CreatedAt/UpdatedAt` e backup completo em JSON facilitam sincronização com Google Drive.
- `IRestTimerPlatform`, `IFileExporter` têm implementações para Android e iOS e versões nulas para outras plataformas
  (Windows/Mac Catalyst: adicionar o TFM e implementar as duas interfaces).
- `ExerciseMedia` preparado para GIF/vídeo; `ProfileSettings`, `DeviceSettings` e o schema aceitam novas colunas via migrações.
- Perfis com `ProfileId` em toda tabela pessoal: as próximas etapas (passos e calorias) entram como novas tabelas pessoais
  (`IProfileOwned`), já cobertas por filtro, backup e exclusão, como o peso (`BodyMeasurements`) entrou na etapa 2.
- `DataSource`, `ExternalId` e o índice único por origem preparam as importações (arquivo, Health Connect, HealthKit) sem
  dupla contagem: reimportar o mesmo registro é recusado pelo banco.
