# CLAUDE.md — guia para assistentes de código neste repositório

GymTrack: app Android e iOS em .NET MAUI (C#/XAML) para registrar treinos de musculação e guardar anos de histórico, 100% offline,
e versão para computador (Windows, macOS e Linux) em Avalonia UI sobre o mesmo núcleo.
Leia também [ARCHITECTURE.md](ARCHITECTURE.md), [DATABASE.md](DATABASE.md) e, para recuperação, platô, deload e progressão,
[docs/inteligencia-de-treino.md](docs/inteligencia-de-treino.md).

## Regras do projeto

- **Não faça commits, pushes, publicação externa nem crie serviços pagos sem autorização explícita do dono do projeto.**
- Toda a interface e as mensagens ao usuário em **português brasileiro**. Identificadores de código em inglês; comentários em pt-BR.
- Offline-first: não adicione dependência de internet, telemetria, login nem a permissão `INTERNET`. Peça só as permissões que a funcionalidade exige.
- Imagens: apenas próprias, de domínio público ou com licença compatível e **atribuição real** (registrada em `Seed/media-manifest.json`).
  Nunca faça hotlink nem invente licenças; na falta de imagem válida, use os placeholders identificados.
  Toda imagem nova também entra em `docs/licenses/imagens-exercicios.md` (autor, licença, link e alterações).
- Nada de botões sem função nem dados mockados permanentes. Dados de exemplo só via `SampleDataService` (marcados com `IsSample`, removíveis).

## Comandos

```bash
dotnet test tests/GymTrack.UnitTests                     # regras puras (rápido)
dotnet test tests/GymTrack.IntegrationTests              # SQLite real + DI completa
dotnet build src/GymTrack.Mobile -f net10.0-android      # app (requer workload maui-android, Android SDK 36, JDK 17/21)
dotnet build src/GymTrack.Mobile -f net10.0-android -p:MauiXamlInflator=XamlC   # também valida os bindings do XAML
dotnet build src/GymTrack.Mobile -f net10.0-ios          # só no macOS (ou Windows com Mac pareado e -p:GymTrackIncludeIos=true)
dotnet build src/GymTrack.Mobile -t:Run -f net10.0-android   # instala e abre no aparelho/emulador
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release   # APK em bin/Release/net10.0-android/publish/
dotnet run --project src/GymTrack.Desktop                # app para computador (só o .NET SDK 10)
dotnet test tests/GymTrack.Desktop.Tests                 # todas as telas do computador, sem janela (GYMTRACK_SCREENSHOTS=pasta)
bash tools/publish-desktop.sh                            # pacotes win-x64, osx-arm64, osx-x64, linux-x64 em artifacts/desktop/
```

Rode os dois projetos de teste antes de concluir qualquer alteração de regra, serviço ou persistência.

## Arquitetura (dependências só para dentro)

`Domain` ← `Application` ← `Infrastructure` ← `Mobile` e `Desktop`

- **Domain**: entidades, enums e regras puras (`Services/Calculators.cs`, `Services/Planning.cs`, `Analytics/Analytics.cs`). Sem EF, sem MAUI.
- **Application**: casos de uso (`Services/*Service.cs`), contratos (`Abstractions`), DTOs (`Models`), validação e textos (`Text/Labels.cs`).
- **Infrastructure**: `GymTrackDbContext`, repositórios, `UnitOfWork`, migrações, seed da biblioteca, mídia, backup.
- **Mobile**: Shell, páginas XAML, ViewModels (CommunityToolkit.Mvvm), serviços de plataforma (`Platforms/Android`).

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
   Exceção documentada: `HealthConnectionRepository.FindProfileOnDeviceAsync` lê as ligações de todos os perfis só para devolver
   qual perfil já usa a plataforma de saúde do aparelho (um perfil por aparelho). Não crie outras sem documentar aqui.
7. Backup: dado novo entra em `BackupData`, `CreateBackupAsync`, `RestoreAsync` (ordem das FKs), `Counts` e `ValidateIntegrity`
   (ids, dono, faixas); a fase que acrescenta dados sobe `BackupService.CurrentFormatVersion`. Backups antigos continuam aceitos.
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

## XAML e MAUI

- **Bindings compilados** em tudo: `x:DataType` na página e em cada `DataTemplate`. No Debug do .NET 10 o XAML é inflado em tempo
  de execução e um binding inválido não falha o build: valide com `-p:MauiXamlInflator=XamlC` (erro XC0045; o aviso MAUI1001
  dessa opção é esperado). O Release já compila com XamlC.
  Binding com `RelativeSource AncestorType` precisa de `x:DataType` explícito no próprio binding:
  `Command="{Binding XCommand, Source={RelativeSource AncestorType={x:Type vm:MyViewModel}}, x:DataType=vm:MyViewModel}"`.
- Use `Microsoft.Maui.Controls.Application` por extenso (o namespace `GymTrack.Application` colide com o tipo).
- Páginas herdam de `BasePage` (repassa `OnAppearing/OnDisappearing` ao ViewModel); ViewModels de `BaseViewModel` (`RunAsync` trata erros).
- Novas páginas: incluir o tipo na lista de rotas de `AppShell.xaml.cs` (abas ficam no `AppShell.xaml`) e registrar com
  `AddPage<Página, ViewModel>` em `MauiProgram.cs` (ambos transientes).
- Estilos e cores só em `Resources/Styles` (`AppThemeBinding` para claro/escuro). Cor nova ou alterada em `Colors.xaml`
  precisa ser repetida em `Helpers/Palette` (gráficos e controles desenhados em código). No tema claro, texto e ícones
  dourados usam `LightAccentText`, nunca `Accent` (contraste). Faixas da recuperação estimada: `Palette.Recovery`
  (`Danger`, `Warning` e `Success`; no claro, `LightDanger`, `LightWarning` e `LightSuccess`). Ícones: constantes em `Helpers/Icons.cs`;
  a fonte `MaterialDesignIcons.ttf` é um **subconjunto** (124 glifos) — um ícone novo exige regerar o subconjunto da fonte MDI
  (`pyftsubset` sobre o `materialdesignicons-webfont.ttf` do pacote `@mdi/font` 7.4.47, com todos os códigos de `Icons.cs`).
- Ajustes nativos ficam em `Platforms/<Plataforma>/HandlerCustomizations.cs` (Android e iOS).
- Código de plataforma só dentro de `Platforms/Android` ou `Platforms/iOS`, ou sob `#if ANDROID` / `#if IOS`.
  Toda nova abstração de plataforma precisa de implementação para os dois sistemas (veja `IRestTimerPlatform` e `IFileExporter`).
- Textos visíveis não citam uma plataforma específica ("Downloads", "Android"…); quando inevitável, venham da implementação de plataforma.
  Exceção: o nome da origem de um dado importado ("Health Connect", "Samsung Health"), que vem de `Labels.Source` ou do provedor.
- Saúde (`IHealthDataProvider`): Android usa a API do sistema `android.health.connect` (Android 14+, sem a biblioteca Jetpack);
  Android 10–13, iOS (HealthKit ainda não implementado) e computador usam `UnavailableHealthDataProvider`. Só leitura, sem
  gravar nada na plataforma. Permissões pedidas só quando a pessoa liga a integração; a de histórico, só em "Importar
  histórico". Permissão nova de saúde: `uses-permission` no manifesto, categoria em `HealthConnectProvider.CategoryPermissions`
  e o texto de `HealthPrivacyText`. A `HealthPrivacyActivity` e o alias `ViewPermissionUsageActivity` (declarado depois dela)
  são exigidos pelo Health Connect para mostrar o pedido de permissões: não remova. Leituras só com o app aberto.
- O build Debug do Android recebe `INTERNET` do SDK (depurador); o Release não pode ter: confira o manifesto gerado em
  `obj/Release/net10.0-android/android/AndroidManifest.xml` ao mexer em dependências.
- Telas que escondem a barra de navegação ou de abas do Shell usam `SafeAreaEdges="Container"`.
  `Platforms/Android/EmulationQuirks.cs` corrige emuladores com CPU emulada por software; não remova.

## Computador (src/GymTrack.Desktop, Avalonia 12)

- Mesmo banco, migrações, regras e backup do celular: nada de lógica nova no Desktop que deveria estar em Domain/Application.
- ViewModels foram copiados do celular e adaptados. **Mudou o comportamento de uma tela no celular? Replique no Desktop**
  (e vice-versa). Diferenças permitidas: tipos de UI (`Bitmap`, `IBrush`, `DispatcherTimer`), textos de mouse/teclado
  ("clique", nunca "toque") e serviços de plataforma (`FileDialogService`, `RestAlerts`).
- `Icons.cs`, `BodyMapGeometry.cs` (mapa corporal, desenho próprio) e `MaterialDesignIcons.ttf` são os do celular (arquivos
  ligados no csproj). Cores em `Styles/Colors.axaml` (faixas da recuperação: `DangerBrush`, `RecoveryMidBrush`, `SuccessBrush`)
  e repetidas em `Helpers/Palette`, iguais às do celular. Não use a classe `accent` em `Button` (já é do tema Fluent);
  para ícone dourado em botão use `gold`.
- O computador não lê plataformas de saúde: dados importados no celular chegam pelo backup e aparecem só leitura.
  Campos inteiros usam `NumberParser.ParseInt` (igual nos dois apps): "9.500" é 9500, nunca 9,5. Quantidades de alimento
  usam `NumberParser.ParseAmount` (também igual): "37,5" e "37.5" são 37,5; "1.500" é 1500.
- Telas: `UserControl` em `Views/` com o mesmo nome da página do celular, `x:DataType` em tudo, cabeçalho `c:PageHeader`
  e registro em `Composition.Pages()`. Navegação por `INavigationService` com as rotas do Shell (veja ARCHITECTURE.md);
  o treino abre sempre em `//home/SessionPage`. Sem perfil ativo, a janela mostra só a tela de abertura (`ProfileFlow.Gate`).
- Rode `dotnet test tests/GymTrack.Desktop.Tests` depois de mexer em tela, estilo, ViewModel ou navegação do Desktop:
  o teste percorre todas as telas nos dois temas e falha com erro de binding.

## Build Release

- `TrimMode=partial`; Domain/Application/Infrastructure, EF Core e Microsoft.Data.Sqlite são `TrimmerRootAssembly` (reflexão do EF).
  Ao adicionar biblioteca baseada em reflexão, avalie incluí-la também.
- RIDs `android-arm64;android-x64`; `minSdk 29`; `allowBackup=false`.
- iOS: mínimo 15.0, somente iPhone. **Não remova** `UseInterpreter`/`MtouchInterpreter` do csproj: sem o interpretador o EF Core
  não monta o modelo no iOS. Novas APIs de "motivo obrigatório" da Apple entram em `Platforms/iOS/PrivacyInfo.xcprivacy`.
- Nunca versione `*.keystore`/`*.jks` nem senhas (já estão no `.gitignore`).
