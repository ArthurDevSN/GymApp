# GymTrack — Gerenciador Pessoal de Treinos

Aplicativo Android e iOS (.NET MAUI) para gerenciar programas de musculação, executar treinos registrando cada série,
acompanhar a evolução e guardar **anos de histórico** com segurança — 100% offline.

## Funcionalidades

- **Início (dashboard)**: treino em andamento, programa ativo, próximo treino sugerido (dias agendados ou rodízio A→B→C),
  escolha manual de qualquer ficha, treinos na semana/mês, tempo e volume do mês, último treino, recordes recentes,
  heatmap de frequência (16 semanas), sequência de semanas e resumo da evolução de cargas.
- **Meus treinos**: programas (nome, descrição, objetivo, datas, observações, status ativo/inativo/arquivado);
  criar, editar, duplicar, ativar (apenas um ativo — garantido também no banco), arquivar, desarquivar e excluir com dupla confirmação.
- **Fichas**: exercícios, ordem (arrastar-e-soltar ou setas), séries, aquecimento, faixa de repetições ou duração, carga sugerida,
  descanso, observações, dias da semana, grupos musculares e duração estimada.
  **Versionamento automático**: alterar uma ficha já utilizada cria uma nova versão e preserva a anterior.
- **Biblioteca com 101 exercícios** em 14 grupos musculares (nome em português e inglês, grupos secundários, equipamento,
  tipo, descrição e instruções), busca sem acentos, filtros por grupo/equipamento, favoritos, exercícios personalizados,
  arquivamento lógico e imagens locais (placeholders identificados + importação da galeria, com zoom).
- **Execução do treino**: registro individual de cada série (carga com decimais, repetições, duração, distância, RPE/RIR opcionais,
  tipo de série: aquecimento, preparatória, trabalho, drop set, back-off, até a falha), séries pré-preenchidas com o último treino,
  coluna "anterior" com indicação visual de melhora/piora, **sugestão de carga** (dupla progressão), detecção de **recorde pessoal em tempo real**,
  adicionar/remover séries e exercícios sem alterar a ficha, pausa/retomada, salvamento automático e recuperação após fechamento inesperado.
- **Cronômetro de descanso**: início automático ao concluir a série, tempo por exercício, pausar, reiniciar, pular, +15 s, +30 s,
  som e vibração opcionais e cálculo correto com o app minimizado. No Android, contagem regressiva na notificação/tela de bloqueio
  (serviço em primeiro plano); no iOS, aviso agendado pelo sistema para o fim do descanso (toca mesmo com o app suspenso).
- **Histórico**: lista cronológica e calendário, filtros por período, programa, ficha, exercício e grupo muscular,
  detalhes completos de cada sessão, correção de registros (recalcula totais e recordes), exclusão com confirmação explícita,
  **comparação entre duas sessões** (inclusive de programas diferentes).
- **Evolução**: por exercício — carga máxima, 1RM estimado, repetições, volume por sessão/semana/mês, frequência,
  recordes; visão geral — volume, frequência, heatmap anual, séries por grupo muscular e sequências.
  Intervalos de 7 e 30 dias, 90 dias, 6 meses, 1 ano e todo o histórico. Métricas incompatíveis com o tipo de exercício não são exibidas.
- **Backup**: exportação completa (.zip com dados, versões, configurações e imagens), salvamento no aparelho
  (Android: `Downloads/GymTrack`; iOS: app Arquivos › No meu iPhone › GymTrack) ou compartilhamento (nuvem, e-mail...),
  restauração validada e **atômica** (com backup de segurança automático antes), exportação CSV.
- **Configurações**: tema dourado em modo escuro (padrão), claro ou seguindo o sistema, kg ou lb, descanso padrão, incremento de carga, início da semana,
  RPE/RIR, tela ligada, cronômetro, som, vibração, notificações, feedback tátil, dados de exemplo removíveis.
- **Privacidade**: sem cadastro, login, internet, telemetria ou publicidade — o APK nem solicita permissão de internet;
  no iOS a única permissão com aviso é a galeria de fotos (exercícios personalizados), além das notificações do cronômetro.

## Estrutura

```
GymTrack.sln
├── src/
│   ├── GymTrack.Domain            Entidades, enums e regras puras (volume, 1RM, recordes, versionamento, frequência)
│   ├── GymTrack.Application       Casos de uso, contratos (repositórios/UoW), validação, DTOs, textos pt-BR
│   ├── GymTrack.Infrastructure    EF Core + SQLite, migrações, repositórios, seed da biblioteca, mídia, backup
│   └── GymTrack.Mobile            App .NET MAUI (Android e iOS): Shell, páginas XAML, ViewModels, serviços de plataforma
├── tests/
│   ├── GymTrack.UnitTests         Regras de domínio, validação, formatação, comparação
│   └── GymTrack.IntegrationTests  SQLite real: migrações, versionamento, histórico, recuperação, recordes, backup
├── tools/                         Scripts de build do APK (PowerShell e bash)
└── docs/licenses/                 Licenças das fontes e ícones
```

Detalhes em [ARCHITECTURE.md](ARCHITECTURE.md), [DATABASE.md](DATABASE.md) e [ROADMAP.md](ROADMAP.md).

## Requisitos

- **.NET SDK 10** (LTS) — `global.json` aceita 10.0.100 ou superior (inclusive .NET 11).
- **Workload .NET MAUI para Android**: `dotnet workload install maui-android`
  (ou Visual Studio 2022 17.14+/2026 com a carga de trabalho ".NET Multi-platform App UI").
- **Android SDK** (plataforma 36) e **JDK 17 ou 21** — instalados pelo Visual Studio, ou via
  `dotnet build src/GymTrack.Mobile -t:InstallAndroidDependencies -f net10.0-android -p:AcceptAndroidSDKLicenses=true`.
- Aparelho com **Android 10 (API 29) ou superior**.

**iOS (opcional)**

- Um **Mac com Xcode** compatível com a versão do .NET para iOS instalada (cada versão do workload exige um Xcode específico).
  No Windows, o Visual Studio usa esse Mac pela rede (**Pair to Mac**); o Hot Restart (deploy sem Mac) não existe no Visual Studio 2026.
- Workload iOS: `dotnet workload install maui-ios` (no Windows, a carga de trabalho do Visual Studio já instala).
- Conta Apple: um Apple ID gratuito instala no seu próprio iPhone pelo Xcode (o app expira em 7 dias);
  TestFlight, App Store ou instalação duradoura exigem o Apple Developer Program (pago).
- iPhone com **iOS 15 ou superior**.

## Executar

```bash
# Testes (não exigem Android)
dotnet test tests/GymTrack.UnitTests
dotnet test tests/GymTrack.IntegrationTests

# Rodar em um aparelho/emulador conectado (Debug)
dotnet build src/GymTrack.Mobile -t:Run -f net10.0-android
```

No Visual Studio: abra `GymTrack.sln`, defina **GymTrack.Mobile** como projeto de inicialização, escolha o aparelho/emulador e pressione F5.

> **Emulador**: prefira um celular real ou um emulador com aceleração de hardware (no Windows, Hyper-V/WHPX).
> Emuladores com CPU emulada por software funcionam (o app tem uma proteção para um defeito numérico desses ambientes),
> mas ficam tão lentos que o Android mostra avisos de "não está respondendo".

### iOS

O alvo `net10.0-ios` entra automaticamente quando o projeto é aberto no macOS. No Windows ele fica desligado para não
exigir um Mac em todo build; para ligá-lo, troque `GymTrackIncludeIos` para `true` no `GymTrack.Mobile.csproj`
(ou passe `-p:GymTrackIncludeIos=true`) e pareie o Visual Studio com o Mac (botão **Pair to Mac** da barra de ferramentas do iOS).

```bash
# No Mac (simulador ou iPhone conectado)
dotnet build src/GymTrack.Mobile -t:Run -f net10.0-ios

# IPA de Release (requer perfil de distribuição do Apple Developer Program)
dotnet publish src/GymTrack.Mobile -f net10.0-ios -c Release
```

No primeiro treino, permita as **notificações**: é por elas que o iPhone avisa o fim do descanso com o app em segundo plano.

## Gerar o APK

```powershell
# Windows
pwsh tools/build-apk.ps1
```
```bash
# Linux/macOS
tools/build-apk.sh "$ANDROID_HOME" "$JAVA_HOME"
```

Ou diretamente:

```bash
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release
# Saída: src/GymTrack.Mobile/bin/Release/net10.0-android/publish/com.gymtrack.app-Signed.apk
```

O APK de Release é assinado com a **chave de depuração** do SDK (adequado para instalação manual).
Para uma chave própria (recomendado se for manter o app instalado por anos — atualizações exigem a mesma assinatura):

```bash
keytool -genkeypair -v -keystore gymtrack.keystore -alias gymtrack -keyalg RSA -keysize 2048 -validity 10000
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release -p:AndroidKeyStore=true \
  -p:AndroidSigningKeyStore=gymtrack.keystore -p:AndroidSigningKeyAlias=gymtrack \
  -p:AndroidSigningKeyPass=SUA_SENHA -p:AndroidSigningStorePass=SUA_SENHA
```

> Guarde o `.keystore` com segurança e fora do controle de versão. Trocar a chave obriga a desinstalar o app —
> **faça um backup completo antes**, pela tela de Configurações.

### Instalar no aparelho

1. Copie o APK para o celular (ou `adb install -r GymTrack-1.0.0.apk`).
2. Permita "Instalar apps desconhecidos" para o app usado para abrir o arquivo.
3. Na primeira vez que iniciar um treino, permita as **notificações** (contagem regressiva na tela de bloqueio).

## Primeiros passos no app

1. **Meus treinos › +** — crie o programa (ex.: "Hipertrofia — Dezembro de 2026") e marque como ativo.
2. **+ Nova ficha** — "Treino A — Peito e tríceps"; adicione exercícios e configure séries, repetições, carga e descanso.
3. **Início › Iniciar treino** — registre cada série tocando no ✓; o descanso começa automaticamente.
4. **Finalizar** — veja o resumo, comparações e recordes. Consulte tudo depois em **Histórico** e **Evolução**.
5. **Configurações › Exportar backup completo** — guarde uma cópia fora do aparelho periodicamente.

Para conhecer o app com dados, use **Carregar exemplo** (programa ABC + 8 semanas fictícias, removível a qualquer momento).

## Licenças de terceiros

Inter (SIL OFL 1.1), Material Design Icons (Apache 2.0), .NET MAUI / EF Core / CommunityToolkit / LiveCharts2 / SkiaSharp (MIT).
As imagens dos exercícios são placeholders próprios; consulte "Imagens dos exercícios" em [ARCHITECTURE.md](ARCHITECTURE.md).
