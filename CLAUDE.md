# CLAUDE.md — guia para assistentes de código neste repositório

GymTrack: app Android e iOS em .NET MAUI (C#/XAML) para registrar treinos de musculação e guardar anos de histórico, offline-first:
tudo funciona sem internet e sem conta. A sincronização opcional entre aparelhos fica desligada por padrão e só existe num build
com o endereço do servidor; o servidor ainda não foi publicado.
É só para celular: Android é a prioridade e o iOS continua compatível. A antiga versão para computador (Avalonia) foi removida.
Leia também [ARCHITECTURE.md](ARCHITECTURE.md), [DATABASE.md](DATABASE.md), para recuperação, platô, deload e progressão,
[docs/inteligencia-de-treino.md](docs/inteligencia-de-treino.md), para grupos (bi-set, superset), troca de exercício no treino,
calculadoras de aquecimento e anilhas e periodização, [docs/recursos-avancados.md](docs/recursos-avancados.md) e, para o Início
configurável, os relatórios (PDF e CSV), os lembretes e a acessibilidade, [docs/inicio-relatorios-lembretes.md](docs/inicio-relatorios-lembretes.md) e,
para a sincronização entre aparelhos, [docs/sincronizacao.md](docs/sincronizacao.md).

## Regras do projeto

- **Commits e envios para o `main` estão liberados** pelo dono do projeto (30/12/2026). Faça o commit quando um trabalho
  estiver pronto e com os testes e builds abaixo rodados, e envie direto para o `main`, sem reescrever o histórico (nada de
  `--force`). **Publicação externa** (Render, Neon, Google Play, App Store) **e serviços pagos continuam exigindo
  autorização explícita do dono do projeto.**
- Toda a interface e as mensagens ao usuário em **português brasileiro**. Identificadores de código em inglês; comentários em pt-BR.
- Offline-first com sincronização opcional, desligada por padrão (decisão D17): o app funciona por inteiro sem internet e sem
  conta, e nada sai do aparelho sem a pessoa ligar a sincronização daquele perfil. A única rede é a sincronização cifrada de
  docs/sincronizacao.md. Não adicione telemetria, anúncios, login de terceiros nem outra dependência de internet. A permissão
  `INTERNET` só existe no build com o servidor da sincronização (`-p:GymTrackSyncServer=https://…`, que a declara em
  `Platforms/Android/SyncPermission.cs`); o build padrão não tem rede. Peça só as permissões que a funcionalidade exige.
- Imagens: apenas próprias, de domínio público ou com licença compatível e **atribuição real** (registrada em `Seed/media-manifest.json`).
  Nunca faça hotlink nem invente licenças; na falta de imagem válida, use os placeholders identificados.
  Toda imagem nova também entra em `docs/licenses/imagens-exercicios.md` (autor, licença, link e alterações).
- Nada de botões sem função nem dados mockados permanentes. Dados de exemplo só via `SampleDataService` (marcados com `IsSample`, removíveis).
- **Só celular**: não crie projeto, alvo (Windows, Mac Catalyst) nem layout pensado para computador ou monitor grande.
  Android primeiro, sem quebrar o iOS: toda mudança de plataforma vale para os dois sistemas. Exceção aprovada (D17, D20): o
  servidor da sincronização, `src/GymTrack.Server` (etapa S2), uma API sem interface e nunca uma versão do app para computador.
  O `Dockerfile` dele e o `render.yaml` da raiz são só do servidor: o app nunca roda em contêiner.

## Comandos

```bash
dotnet test tests/GymTrack.UnitTests                     # regras puras (rápido)
dotnet test tests/GymTrack.IntegrationTests              # SQLite real + DI completa
GYMTRACK_TEST_PG='Host=localhost;Username=…;Password=…;Database=postgres' dotnet test tests/GymTrack.Server.Tests   # servidor (PostgreSQL 15+)
node --test tests/GymTrack.Server.Tests/web/keys.test.mjs   # cálculo da chave na página de exclusão de conta
dotnet build src/GymTrack.Mobile -f net10.0-android      # app (requer workload maui-android, Android SDK 36, JDK 17/21)
dotnet build src/GymTrack.Mobile -f net10.0-android -p:MauiXamlInflator=XamlC   # também valida os bindings do XAML
dotnet build src/GymTrack.Mobile -f net10.0-ios          # só no macOS (ou Windows com Mac pareado e -p:GymTrackIncludeIos=true)
dotnet build src/GymTrack.Mobile -t:Run -f net10.0-android   # instala e abre no aparelho/emulador
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release   # APK em bin/Release/net10.0-android/publish/
dotnet build src/GymTrack.Mobile -f net10.0-android -p:GymTrackSyncServer=https://sync.exemplo.com.br/   # com sincronização (só https, na raiz)
docker build -f src/GymTrack.Server/Dockerfile -t gymtrack-server .   # imagem do servidor para o Render (seção 14 de docs/sincronizacao.md)
```

Rode os dois projetos de teste antes de concluir qualquer alteração de regra, serviço ou persistência. Mudou o servidor
(`src/GymTrack.Server`) ou o contrato da API (`SyncApi`)? Rode também os testes do servidor e o teste em Node. Sem
`GYMTRACK_TEST_PG`, os testes que usam o banco são pulados, e isso não vale como execução. Isso inclui os testes de ponta a
ponta do app contra o servidor real (`tests/GymTrack.IntegrationTests/SyncServerTests.cs`).

## Arquitetura (dependências só para dentro)

`Domain` ← `Application` ← `Infrastructure` ← `Mobile`

- **Domain**: entidades, enums e regras puras (`Services/Calculators.cs`, `Services/Planning.cs`, `Analytics/Analytics.cs`). Sem EF, sem MAUI.
- **Application**: casos de uso (`Services/*Service.cs`), contratos (`Abstractions`), DTOs (`Models`), validação e textos (`Text/Labels.cs`).
- **Infrastructure**: `GymTrackDbContext`, repositórios, `UnitOfWork`, migrações, seed da biblioteca, mídia, backup.
- **Mobile**: Shell, páginas XAML, ViewModels (CommunityToolkit.Mvvm), serviços de plataforma (`Platforms/Android` e `Platforms/iOS`).
- **Server** (fora do app, só a sincronização): depende apenas da Application. Banco PostgreSQL com migrações próprias em
  `src/GymTrack.Server/Data/Migrations`. Imagem em `src/GymTrack.Server/Dockerfile`, construída da raiz (o `.dockerignore`
  só deixa entrar Domain, Application e Server), e Blueprint do Render em `render.yaml`. O Render passa as variáveis do
  serviço ao build: não declare `ARG` com o nome de uma delas. Lá, o IP vem do `CF-Connecting-IP` (`Sync:ClientIpHeader`).

Regras práticas:

- Regra de negócio vai para Domain/Application, nunca para code-behind ou ViewModel.
- Todo método de serviço que acessa o banco começa com `await using var uow = await uowFactory.CreateAsync();`
  (continua no pool de threads — o SQLite executa o "async" do EF Core de forma síncrona). Não use `uowFactory.Create()` direto
  em código chamado pela interface. Operações longas fora de UoW: `await Background.Switch();`.
  A unidade de trabalho é a do perfil ativo; para outro perfil (criação, exemplo, recálculos), `CreateForProfileAsync(id)`.
- Por isso, serviços **não** podem tocar em UI nem disparar eventos que a UI trate sem `MainThread`.
- Operações que alteram várias entidades usam `uow.InTransactionAsync(...)`.
- Formatação de números/datas/unidades via `Labels` (cultura pt-BR). Quantidades com singular/plural: `Labels.Count(n, "série", "séries")`.
- Cargas são gravadas sempre em **kg** (`decimal`); a conversão para lb é feita só na exibição/entrada (`UnitConverter`).

## Invariantes do histórico (não quebre)

1. Sessões guardam snapshot (nomes, versão, imagem, planejamento). Telas de histórico leem o snapshot, nunca a ficha/exercício atual.
   Registros do diário alimentar também: guardam os valores do alimento no momento do registro (`FoodEntry.CopyFrom`);
   corrigir o alimento só os altera quando a pessoa pede.
2. Alterar a estrutura de uma ficha já usada cria nova `WorkoutTemplateVersion` (`TemplateVersioningPolicy`). Não edite versões usadas.
3. Exercícios/fichas referenciados são arquivados, não apagados. Exclusão definitiva exige confirmação explícita.
4. Recordes (`PersonalRecords`) são derivados: após corrigir/excluir sessões ou restaurar backup, recalcule (`PersonalRecordService`).
5. Mudança de schema = nova migração EF Core (veja DATABASE.md), nunca alteração manual do banco. Preserve dados existentes.
6. Dados pessoais são do perfil: toda tabela pessoal nova implementa `IProfileOwned` (`ProfileId` obrigatório, filtro global,
   carimbo e falha fechada no `GymTrackDbContext`) e entra no backup e na exclusão de perfil. Bibliotecas são compartilhadas;
   itens personalizados delas têm `OwnerProfileId`. `IgnoreQueryFilters()` só no código de manutenção (backup, exclusão de perfil)
   e em verificações de referência entre perfis antes de apagar algo compartilhado (exercício, arquivo de mídia).
   Exceções documentadas:
   - `HealthConnectionRepository.FindProfileOnDeviceAsync` lê as ligações de todos os perfis só para devolver qual perfil já
     usa a plataforma de saúde do aparelho (um perfil por aparelho);
   - `SyncStateRepository.FindProfileUsingAccountAsync` lê os vínculos da sincronização de todos os perfis só para devolver
     qual perfil já usa uma conta (uma conta por perfil neste aparelho).

   Não crie outras sem documentar aqui.
7. Backup: dado novo entra em `BackupData`, `CreateBackupAsync`, `RestoreAsync` (ordem das FKs), `Counts` e `ValidateIntegrity`
   (ids, dono, faixas); a fase que acrescenta dados sobe `BackupService.CurrentFormatVersion`. Backups antigos continuam aceitos.
   Exceção: o estado da sincronização (invariante 13) não entra no backup.
8. Dados importados guardam a origem (`DataSource`, identificador externo) e não são contados duas vezes (índice único por origem).
   Fontes diferentes nunca se somam: a atividade diária usa uma fonte por dia e métrica (`ActivitySourcePolicy`). Registros da
   plataforma de saúde são espelho da origem: não são editados nem excluídos um a um (saem por "Apagar dados importados").
9. Medição ≠ estimativa: grave só o que foi medido ou informado; valores calculados (composição, tendência, gasto energético)
   são derivados na exibição e identificados como cálculo/estimativa. Arquivos do usuário (fotos) saem só quando nenhuma linha
   de nenhum perfil os usa (`MediaCleanup`). **Vazio não é zero**: nutriente não informado é nulo; totais e médias o tratam
   como desconhecido ("—", `NutritionTotals.IsUnknown`), dia sem registro não entra em média nem em saldo, e nenhuma meta é
   definida automaticamente. Nada de energia estimada (basal, ativa, total, saldo) é gravado.
10. Inteligência de treino (recuperação muscular, tendência/platô, deload, sugestão de carga) é **derivada e informativa**:
   regras no Domain (`MuscleRecoveryCalculator`, `PlateauDetectionCalculator`, `DeloadRecommendationCalculator`,
   `LoadSuggestionCalculator`), nada gravado, nenhuma sugestão bloqueia o treino ou altera fichas, programas e cargas sozinha,
   e os textos falam em estimativa, nunca em medida da recuperação do corpo. Limites e fórmulas em docs/inteligencia-de-treino.md:
   mudou uma regra, atualize o documento, os textos da tela (`TrainingText.cs`) e os testes.
11. Grupos e trocas são do snapshot: `GroupNumber` (vizinhos com o mesmo número formam um grupo; regras só em `ExerciseGrouping`)
   é normalizado ao salvar, e juntar/separar numa ficha usada cria versão. Mudanças durante o treino (agrupar, separar, trocar
   exercício, aplicar aquecimento) alteram só a sessão, nunca a ficha. Um exercício trocado guarda o executado em `ExerciseId`
   e o planejado em `ReplacedExerciseId`/`ReplacedExerciseName` (sem FK, mas conta como referência). Ciclos de periodização
   nunca ativam programas sozinhos. Regras e limites em docs/recursos-avancados.md: mudou uma regra, atualize o documento,
   os textos (`AdvancedTrainingText.cs`) e os testes.
12. Início, relatórios e lembretes. O layout do Início é gravado pelas chaves de texto de `DashboardLayout`, nunca pelo número
   do enum; cartão novo entra escondido no padrão e só é calculado quando está visível. Relatórios e PDF são derivados (nada
   gravado): tela, PDF e CSV saem do mesmo `ReportDocument`, e o PDF é gerado em `Infrastructure/Reports` sem biblioteca nem
   serviço externo. Lembretes são opcionais (sem linha = desligado, nunca ligados sozinhos); as regras ficam em `ReminderRules`
   (as mesmas na tela e no backup) e os limites contra excesso em `ReminderPlanner` (7 dias, 60 avisos, prioridade). Mudança
   que altere o que os lembretes mostram (perfis, PIN, restauração) chama `ReminderScheduler.RequestRefresh()`. Aviso de perfil
   com PIN não mostra nome nem assunto. Regras em docs/inicio-relatorios-lembretes.md: mudou uma regra, atualize o documento,
   os textos (`HomeText`, `ReportText`, `ReminderText`) e os testes.
13. Sincronização (opcional; S1, S2 e S3 entregues, servidor ainda não publicado). Os dados viram documentos com nome estável (`SyncDocName`,
   gravado pela chave de texto de `SyncDocKinds`, nunca pelo número do enum). A biblioteca é referenciada pela `SeedKey` e os
   itens próprios pelo id. O conteúdo é JSON canônico, igual em todos os aparelhos. Só sai o que `SyncScope` inclui: nada de
   exemplo, treino em andamento, dado de plataforma de saúde, foto, lembrete, recorde, PIN, foto do perfil, preferência do
   aparelho (tema, som, vibração, notificações, tela ligada) nem imagem escolhida. Aplicar (`SyncDocumentStore`) segue as
   regras dos serviços:
   - um documento por vez, num ponto de salvamento;
   - referência que não chegou fica para depois e nunca vira nula;
   - exclusão de algo usado aqui arquiva ou mantém;
   - nada do aparelho é sobrescrito;
   - programa ativo e número de versão se resolvem igual nos dois aparelhos (`ActiveProgramRule`, `TemplateVersionNumbering`);
   - os recordes são recalculados.
   A aplicação roda no contexto do perfil, sem `IgnoreQueryFilters()` novo (a única exceção da sincronização é a da
   invariante 6, que só lê vínculos). Campo novo numa entidade que sincroniza entra no documento
   (`Infrastructure/Sync/SyncDocs.cs`), na leitura, na aplicação e nos testes. Documento de app mais novo (tipo, campo ou valor
   desconhecido) fica para depois e nunca é aplicado pela metade. A chave da conta nunca vai para o banco, o backup ou
   registros. Itens com o mesmo nome criados em dois aparelhos continuam dois; só os de chave natural viram um.
   No app (S3):
   - o estado (`SyncLinks`, `SyncDocStates`, `SyncPendingDocuments`) é `IProfileOwned`, sai com o perfil e fica fora do
     backup (exceção à invariante 7); restaurar um backup o apaga em todos os perfis, com as chaves do cofre;
   - a chave e o token ficam só no `ISecureStore` (`SyncSecrets`); uma falha do cofre registra só o tipo do erro;
   - uma versão de ficha já sincronizada conta como usada;
   - a detecção compara hashes de uma leitura completa (fonte da verdade); o motor (`SyncEngine`) decide pelo carimbo, ou
     pelo lado escolhido até a primeira leitura completa, e nunca sobrescreve documento de app mais novo;
   - os gatilhos são só abrir o app (no máximo a cada 30 min), terminar um treino e o botão. Nada roda com o app fechado;
   - depois de aplicar, os lembretes são refeitos, e as telas com `ReloadsAfterSync` se recarregam.

   Regras em docs/sincronizacao.md: mudou uma regra, atualize o documento, `SyncText` e os testes.
   O servidor (S2) guarda só envelopes cifrados e hashes: nada legível, sem IP e sem conteúdo nos registros. O contrato
   (`Application/Sync/SyncApi.cs`) é o mesmo no app e no servidor. Se ele mudar, atualize também o servidor, a página de
   exclusão de conta (`wwwroot/excluir-conta/keys.mjs`, que repete a derivação da chave) e os testes.

## XAML e MAUI

- **Bindings compilados** em tudo: `x:DataType` na página e em cada `DataTemplate`. No Debug do .NET 10 o XAML é inflado em tempo
  de execução e um binding inválido não falha o build: valide com `-p:MauiXamlInflator=XamlC` (erro XC0045; o aviso MAUI1001
  dessa opção é esperado). O Release já compila com XamlC.
  Binding com `RelativeSource AncestorType` precisa de `x:DataType` explícito no próprio binding:
  `Command="{Binding XCommand, Source={RelativeSource AncestorType={x:Type vm:MyViewModel}}, x:DataType=vm:MyViewModel}"`.
- Use `Microsoft.Maui.Controls.Application` por extenso (o namespace `GymTrack.Application` colide com o tipo).
- Páginas herdam de `BasePage` (repassa `OnAppearing/OnDisappearing` ao ViewModel); ViewModels de `BaseViewModel` (`RunAsync` trata erros).
  Tela de lista ou de resumo com dados que sincronizam sobrescreve `ReloadsAfterSync` (recarrega quando uma sincronização
  grava algo e ela está na frente); tela de edição não, para não perder o que a pessoa digita.
- Novas páginas: incluir o tipo na lista de rotas de `AppShell.xaml.cs` (abas ficam no `AppShell.xaml`) e registrar com
  `AddPage<Página, ViewModel>` em `MauiProgram.cs` (ambos transientes).
- Estilos e cores só em `Resources/Styles` (`AppThemeBinding` para claro/escuro). Cor nova ou alterada em `Colors.xaml`
  precisa ser repetida em `Helpers/Palette` (gráficos e controles desenhados em código). No tema claro, texto e ícones
  dourados usam `LightAccentText`, nunca `Accent` (contraste). Faixas da recuperação estimada: `Palette.Recovery`
  (`Danger`, `Warning` e `Success`; no claro, `LightDanger`, `LightWarning` e `LightSuccess`). Fases dos ciclos:
  `Palette.Phase` (`Info`, `ChartAccent`, `Danger`, `Warning`, `Success` e `TextTertiary`). Ícones: constantes em `Helpers/Icons.cs`;
  a fonte `MaterialDesignIcons.ttf` é um **subconjunto** (124 glifos) — um ícone novo exige regerar o subconjunto da fonte MDI
  (`pyftsubset` sobre o `materialdesignicons-webfont.ttf` do pacote `@mdi/font` 7.4.47, com todos os códigos de `Icons.cs`).
- Ajustes nativos ficam em `Platforms/<Plataforma>/HandlerCustomizations.cs` (Android e iOS).
- Código de plataforma só dentro de `Platforms/Android` ou `Platforms/iOS`, ou sob `#if ANDROID` / `#if IOS`.
  Toda nova abstração de plataforma precisa de implementação para os dois sistemas (veja `IRestTimerPlatform`, `IFileExporter`
  e `IReminderPlatform`);
  não há implementação genérica de reserva: `MauiProgram` dá `#error` em qualquer alvo que não seja Android ou iOS.
- Textos visíveis não citam uma plataforma específica ("Downloads", "Android"…); quando inevitável, venham da implementação de plataforma.
  Exceção: o nome da origem de um dado importado ("Health Connect", "Samsung Health"), que vem de `Labels.Source` ou do provedor.
- Números digitados: campos inteiros usam `NumberParser.ParseInt` (`Helpers/Helpers.cs`): "9.500" é 9500, nunca 9,5.
  Quantidades de alimento usam `NumberParser.ParseAmount`: "37,5" e "37.5" são 37,5; "1.500" é 1500.
- Saúde (`IHealthDataProvider`): Android usa a API do sistema `android.health.connect` (Android 14+, sem a biblioteca Jetpack);
  Android 10–13 e iOS (HealthKit ainda não implementado) usam `UnavailableHealthDataProvider`. Só leitura, sem
  gravar nada na plataforma. Permissões pedidas só quando a pessoa liga a integração; a de histórico, só em "Importar
  histórico". Permissão nova de saúde: `uses-permission` no manifesto, categoria em `HealthConnectProvider.CategoryPermissions`
  e o texto de `HealthPrivacyText`. A `HealthPrivacyActivity` e o alias `ViewPermissionUsageActivity` (declarado depois dela)
  são exigidos pelo Health Connect para mostrar o pedido de permissões: não remova. Leituras só com o app aberto.
- Notificações: o cronômetro de descanso e os lembretes não se misturam. No Android, os lembretes usam o canal `reminders`,
  o id 4200 e alarmes **inexatos** (`SetAndAllowWhileIdle`): não peça `SCHEDULE_EXACT_ALARM` nem `USE_EXACT_ALARM`.
  `RECEIVE_BOOT_COMPLETED` existe só para o `ReminderRescheduleReceiver`, e os dois receptores ficam `exported=false`.
  No iOS, os lembretes usam os identificadores `gymtrack.reminder.N`, e só eles são removidos ao refazer a agenda.
  O toque passa por `ReminderLink`/`ReminderNavigator`.
- Acessibilidade:
  - O estilo `Icon` (e os derivados) tira o glifo da leitura de tela. Ícone que informa algo sozinho recebe
    `SemanticProperties.Description` e `AutomationProperties.IsInAccessibleTree="True"`.
  - Em `Entry`, `Picker`, `DatePicker` e `TimePicker` use `SemanticProperties.Hint`, nunca `Description`: no Android, a
    descrição de um campo editável entra no texto lido e atrapalha a edição.
  - `Switch`, `CheckBox`, botões só com ícone e imagens usam `Description`. Imagem decorativa fica com `IsInAccessibleTree="False"`.
  - Gráfico novo recebe descrição em texto (`ChartText.Describe`, só com valores medidos), e controle desenhado em código
    também se descreve, ou sai da leitura quando o texto ao lado já traz os dados.
  - Chips falam pelo `ChipItem.SpokenText`; use `SpokenLabel` para abreviações.
  - Área de toque de pelo menos 44.
- O build Debug do Android recebe `INTERNET` do SDK (depurador). O Release só pode ter no build com `GymTrackSyncServer`: confira
  o manifesto gerado em `obj/Release/net10.0-android/android/AndroidManifest.xml` ao mexer em dependências (sem a propriedade,
  nenhuma `INTERNET`).
- Telas que escondem a barra de navegação ou de abas do Shell usam `SafeAreaEdges="Container"`.
  `Platforms/Android/EmulationQuirks.cs` corrige emuladores com CPU emulada por software; não remova.

## Build Release

- `TrimMode=partial`; Domain/Application/Infrastructure, EF Core e Microsoft.Data.Sqlite são `TrimmerRootAssembly` (reflexão do EF).
  Ao adicionar biblioteca baseada em reflexão, avalie incluí-la também.
- RIDs `android-arm64;android-x64`; `minSdk 29`; `allowBackup=false`.
- iOS: mínimo 15.0, somente iPhone. **Não remova** `UseInterpreter`/`MtouchInterpreter` do csproj: sem o interpretador o EF Core
  não monta o modelo no iOS. Novas APIs de "motivo obrigatório" da Apple entram em `Platforms/iOS/PrivacyInfo.xcprivacy`.
- Nunca versione `*.keystore`/`*.jks` nem senhas (já estão no `.gitignore`).
