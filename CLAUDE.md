# CLAUDE.md — guia para assistentes de código neste repositório

GymTrack: app Android e iOS em .NET MAUI (C#/XAML) para registrar treinos de musculação e guardar anos de histórico, 100% offline.
Leia também [ARCHITECTURE.md](ARCHITECTURE.md) e [DATABASE.md](DATABASE.md).

## Regras do projeto

- **Não faça commits, pushes, publicação externa nem crie serviços pagos sem autorização explícita do dono do projeto.**
- Toda a interface e as mensagens ao usuário em **português brasileiro**. Identificadores de código em inglês; comentários em pt-BR.
- Offline-first: não adicione dependência de internet, telemetria, login nem a permissão `INTERNET`. Peça só as permissões que a funcionalidade exige.
- Imagens: apenas próprias, de domínio público ou com licença compatível e **atribuição real** (registrada em `Seed/media-manifest.json`).
  Nunca faça hotlink nem invente licenças; na falta de imagem válida, use os placeholders identificados.
- Nada de botões sem função nem dados mockados permanentes. Dados de exemplo só via `SampleDataService` (marcados com `IsSample`, removíveis).

## Comandos

```bash
dotnet test tests/GymTrack.UnitTests                     # regras puras (rápido)
dotnet test tests/GymTrack.IntegrationTests              # SQLite real + DI completa
dotnet build src/GymTrack.Mobile -f net10.0-android      # app (requer workload maui-android, Android SDK 36, JDK 17/21)
dotnet build src/GymTrack.Mobile -f net10.0-ios          # só no macOS (ou Windows com Mac pareado e -p:GymTrackIncludeIos=true)
dotnet build src/GymTrack.Mobile -t:Run -f net10.0-android   # instala e abre no aparelho/emulador
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release   # APK em bin/Release/net10.0-android/publish/
```

Rode os dois projetos de teste antes de concluir qualquer alteração de regra, serviço ou persistência.

## Arquitetura (dependências só para dentro)

`Domain` ← `Application` ← `Infrastructure` ← `Mobile`

- **Domain**: entidades, enums e regras puras (`Services/Calculators.cs`, `Services/Planning.cs`, `Analytics/Analytics.cs`). Sem EF, sem MAUI.
- **Application**: casos de uso (`Services/*Service.cs`), contratos (`Abstractions`), DTOs (`Models`), validação e textos (`Text/Labels.cs`).
- **Infrastructure**: `GymTrackDbContext`, repositórios, `UnitOfWork`, migrações, seed da biblioteca, mídia, backup.
- **Mobile**: Shell, páginas XAML, ViewModels (CommunityToolkit.Mvvm), serviços de plataforma (`Platforms/Android`).

Regras práticas:

- Regra de negócio vai para Domain/Application, nunca para code-behind ou ViewModel.
- Todo método de serviço que acessa o banco começa com `await using var uow = await uowFactory.CreateAsync();`
  (continua no pool de threads — o SQLite executa o "async" do EF Core de forma síncrona). Não use `uowFactory.Create()` direto
  em código chamado pela interface. Operações longas fora de UoW: `await Background.Switch();`.
- Por isso, serviços **não** podem tocar em UI nem disparar eventos que a UI trate sem `MainThread`.
- Operações que alteram várias entidades usam `uow.InTransactionAsync(...)`.
- Formatação de números/datas/unidades via `Labels` (cultura pt-BR). Quantidades com singular/plural: `Labels.Count(n, "série", "séries")`.
- Cargas são gravadas sempre em **kg** (`decimal`); a conversão para lb é feita só na exibição/entrada (`UnitConverter`).

## Invariantes do histórico (não quebre)

1. Sessões guardam snapshot (nomes, versão, imagem, planejamento). Telas de histórico leem o snapshot, nunca a ficha/exercício atual.
2. Alterar a estrutura de uma ficha já usada cria nova `WorkoutTemplateVersion` (`TemplateVersioningPolicy`). Não edite versões usadas.
3. Exercícios/fichas referenciados são arquivados, não apagados. Exclusão definitiva exige confirmação explícita.
4. Recordes (`PersonalRecords`) são derivados: após corrigir/excluir sessões ou restaurar backup, recalcule (`PersonalRecordService`).
5. Mudança de schema = nova migração EF Core (veja DATABASE.md), nunca alteração manual do banco. Preserve dados existentes.

## XAML e MAUI

- **Bindings compilados** em tudo: `x:DataType` na página e em cada `DataTemplate`.
  Binding com `RelativeSource AncestorType` precisa de `x:DataType` explícito no próprio binding:
  `Command="{Binding XCommand, Source={RelativeSource AncestorType={x:Type vm:MyViewModel}}, x:DataType=vm:MyViewModel}"`.
- Use `Microsoft.Maui.Controls.Application` por extenso (o namespace `GymTrack.Application` colide com o tipo).
- Páginas herdam de `BasePage` (repassa `OnAppearing/OnDisappearing` ao ViewModel); ViewModels de `BaseViewModel` (`RunAsync` trata erros).
- Novas páginas: incluir o tipo na lista de rotas de `AppShell.xaml.cs` (abas ficam no `AppShell.xaml`) e registrar com
  `AddPage<Página, ViewModel>` em `MauiProgram.cs` (ambos transientes).
- Estilos e cores só em `Resources/Styles` (`AppThemeBinding` para claro/escuro). Cor nova ou alterada em `Colors.xaml`
  precisa ser repetida em `Helpers/Palette` (gráficos e controles desenhados em código). No tema claro, texto e ícones
  dourados usam `LightAccentText`, nunca `Accent` (contraste). Ícones: constantes em `Helpers/Icons.cs`;
  a fonte `MaterialDesignIcons.ttf` é um **subconjunto** (97 glifos) — um ícone novo exige regerar o subconjunto da fonte MDI.
- Ajustes nativos ficam em `Platforms/<Plataforma>/HandlerCustomizations.cs` (Android e iOS).
- Código de plataforma só dentro de `Platforms/Android` ou `Platforms/iOS`, ou sob `#if ANDROID` / `#if IOS`.
  Toda nova abstração de plataforma precisa de implementação para os dois sistemas (veja `IRestTimerPlatform` e `IFileExporter`).
- Textos visíveis não citam uma plataforma específica ("Downloads", "Android"…); quando inevitável, venham da implementação de plataforma.
- Telas que escondem a barra de navegação ou de abas do Shell usam `SafeAreaEdges="Container"`.
  `Platforms/Android/EmulationQuirks.cs` corrige emuladores com CPU emulada por software; não remova.

## Build Release

- `TrimMode=partial`; Domain/Application/Infrastructure, EF Core e Microsoft.Data.Sqlite são `TrimmerRootAssembly` (reflexão do EF).
  Ao adicionar biblioteca baseada em reflexão, avalie incluí-la também.
- RIDs `android-arm64;android-x64`; `minSdk 29`; `allowBackup=false`.
- iOS: mínimo 15.0, somente iPhone. **Não remova** `UseInterpreter`/`MtouchInterpreter` do csproj: sem o interpretador o EF Core
  não monta o modelo no iOS. Novas APIs de "motivo obrigatório" da Apple entram em `Platforms/iOS/PrivacyInfo.xcprivacy`.
- Nunca versione `*.keystore`/`*.jks` nem senhas (já estão no `.gitignore`).
