# GymTrack — Gerenciador Pessoal de Treinos

Aplicativo Android e iOS (.NET MAUI) para gerenciar programas de musculação, executar treinos registrando cada série,
acompanhar a evolução e guardar **anos de histórico** com segurança — 100% offline.
Também há uma **versão para computador** (Windows, macOS e Linux, com Avalonia UI) com as mesmas funcionalidades,
o mesmo banco e o mesmo formato de backup — veja [Versão para computador](#versão-para-computador-windows-macos-e-linux).

## Funcionalidades

- **Perfis locais**: várias pessoas no mesmo aparelho ou computador, cada uma com os próprios programas, treinos, histórico,
  recordes, favoritos, observações, exercícios personalizados e preferências (a biblioteca de exercícios é compartilhada).
  Nome, foto, nascimento (idade calculada), sexo biológico, altura, objetivo (emagrecimento, hipertrofia, ganho de peso,
  manutenção, condicionamento físico), experiência com musculação, unidade de peso e peso inicial opcionais;
  **metas diárias** opcionais (passos, calorias, proteína, carboidratos, gorduras, fibras e água) e **resumo do perfil**
  (dados pessoais, metas, corpo e treino); **PIN opcional** com código de recuperação;
  troca rápida (pelo avatar no Início ou pelo menu lateral no computador) e "Perguntar o perfil ao abrir" para aparelhos
  compartilhados. O PIN protege as telas do perfil, não o arquivo do banco.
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
  arquivamento lógico e imagens locais (ilustrações de execução com licença livre para 94 exercícios — 75 delas animadas em GIF,
  alternando o início e o fim do movimento —, placeholders identificados nos demais e importação da galeria, com zoom).
- **Execução do treino**: registro individual de cada série (carga com decimais, repetições, duração, distância, RPE/RIR opcionais,
  tipo de série: aquecimento, preparatória, trabalho, drop set, back-off, até a falha), séries pré-preenchidas com o último treino,
  coluna "anterior" com indicação visual de melhora/piora, **sugestão de carga** (dupla progressão que considera as duas últimas
  sessões, RPE/RIR e a tendência do exercício, sempre aplicada só quando você toca em "Aplicar"), detecção de **recorde pessoal em tempo real**,
  adicionar/remover séries e exercícios sem alterar a ficha, pausa/retomada, salvamento automático e recuperação após fechamento inesperado.
- **Cronômetro de descanso**: início automático ao concluir a série, tempo por exercício, pausar, reiniciar, pular, +15 s, +30 s,
  som e vibração opcionais e cálculo correto com o app minimizado. No Android, contagem regressiva na notificação/tela de bloqueio
  (serviço em primeiro plano); no iOS, aviso agendado pelo sistema para o fim do descanso (toca mesmo com o app suspenso).
- **Histórico**: lista cronológica e calendário, filtros por período, programa, ficha, exercício e grupo muscular,
  detalhes completos de cada sessão, correção de registros (recalcula totais e recordes), exclusão com confirmação explícita,
  **comparação entre duas sessões** (inclusive de programas diferentes).
- **Evolução**: segmentos **Treino**, **Corpo**, **Atividade** e **Nutrição**. Por exercício — carga máxima, 1RM estimado, repetições, volume por
  sessão/semana/mês, frequência, recordes; visão geral — volume, frequência, heatmap anual, séries por grupo muscular e sequências.
  Intervalos de 7 e 30 dias, 90 dias, 6 meses, 1 ano e todo o histórico. Métricas incompatíveis com o tipo de exercício não são exibidas.
  Cada exercício mostra também a **tendência das últimas 8 semanas** (em progressão, possível estagnação ou queda) com os
  indicadores que a fundamentam.
  Em Nutrição: consumo de hoje com a meta, médias dos últimos 30 dias, água, gasto estimado e calorias por dia registrado.
- **Recuperação muscular** (estimativa, em Evolução › Treino): recuperação estimada de cada grupo muscular a partir dos treinos
  registrados — séries, volume, carga, repetições, RPE/RIR, grupos principais e secundários e tempo desde o treino —, comparada
  com o que você costuma fazer; faixas baixa, intermediária e elevada num **mapa corporal** (frente e costas), grupos treinados
  recentemente e mais recuperados, previsão, distribuição semanal do estímulo e as fichas do programa ativo ordenadas pela
  recuperação dos grupos que trabalham. Também a **semana mais leve (deload)** — cinco sinais, sugestão opcional — e a lista de
  exercícios em progressão, estagnação ou queda. É uma estimativa, não uma medida do corpo: nada impede iniciar um treino e
  nada altera fichas ou programas. Cálculo em [docs/inteligencia-de-treino.md](docs/inteligencia-de-treino.md).
- **Corpo e peso**: registro do peso (kg ou lb, conforme as preferências) com gordura corporal, composição (massa magra, massa de
  gordura, massa muscular) e observações opcionais, data e hora; correção e exclusão; em Evolução › Corpo, último peso, variação,
  menor e maior peso do período, gordura corporal, gráficos de peso (com a **tendência** que suaviza a oscilação diária) e de
  gordura, peso atual e inicial, variação total, média dos últimos 7 dias, variação contra a semana anterior, evolução da tendência
  em 30, 90, 180 e 365 dias, comparação com o período anterior e a composição mais recente (valores calculados marcados como
  estimativas); histórico completo por mês com a variação em relação ao registro anterior; peso inicial ao criar o perfil. Cada
  registro guarda a origem (digitado, arquivo ou Health Connect); os importados ficam como vieram, só leitura.
- **Medidas corporais**: cintura, abdômen, peito, quadril, pescoço, braços, antebraço, coxas e panturrilhas, em centímetros; cada
  local com histórico e gráfico próprios; comparação entre duas datas; correção e exclusão de um dia.
- **Fotos de evolução**: importadas da galeria (no computador, de um arquivo), com data, ângulo (frente, lado, costas) e
  observações; linha do tempo por mês com filtro por ângulo; comparação lado a lado com o intervalo e o peso de cada data. As fotos
  ficam só no aparelho e entram no backup.
- **Atividade diária**: passos, distância, energia ativa e frequência cardíaca (repouso e média) por dia, digitados, importados de
  um arquivo CSV ou lidos do **Health Connect** (Android 14 ou mais novo); atividades físicas com início e fim (caminhada,
  corrida, bicicleta…) digitadas ou importadas. Em Evolução › Atividade: hoje, médias e totais dos últimos 30 dias, dias que
  bateram a meta de passos, gráficos de passos e energia, atividades e dias recentes. **Fontes nunca se somam**: para cada dia e
  métrica vale uma só — digitado › Health Connect › arquivo — e as demais aparecem como "outras fontes"; uma atividade que
  coincide com um treino do GymTrack é só sinalizada.
- **Integração com o Health Connect** (opcional, só leitura): escolha das categorias (passos, distância, energia ativa,
  exercícios, peso, composição corporal, frequência cardíaca), permissões pedidas só ao ligar, atualização ao abrir o app
  (últimos 30 dias, no máximo a cada 15 min) ou manual, importação do histórico (1, 2 ou 5 anos) com a permissão própria,
  registro de importações, desligar mantendo ou apagando os dados e "Apagar dados importados". Dados do Samsung Health e do
  Galaxy Watch chegam pelo Health Connect, quando o app da Samsung está configurado para enviá-los. Um perfil por aparelho.
  No iPhone (HealthKit) e no computador a integração não está disponível: use o CSV (no computador, os dados importados
  no celular chegam pelo backup). Detalhes em [docs/integracoes-saude.md](docs/integracoes-saude.md).
- **Alimentação**: cadastro dos seus alimentos (nome, categoria, descrição, unidade — g, ml ou unidade —, quantidade de
  referência, calorias e, opcionais, proteínas, carboidratos, gorduras e fibras: campo vazio é "não informado", nunca zero), busca
  sem acentos, filtros por categoria, favoritos e recentes; alimento já usado é arquivado, não apagado. **Diário alimentar** com
  8 refeições (café da manhã, lanche da manhã, almoço, lanche da tarde, pré-treino, pós-treino, jantar e ceia): quantidades
  fracionadas (37,5 g, 1,5 un.), correção da quantidade, da refeição e do dia, exclusão, cópia para outra refeição,
  **refeições favoritas** (salvar, aplicar, renomear e excluir) e reutilização das refeições dos últimos 30 dias. Cada registro
  guarda uma cópia dos valores do alimento: corrigir o alimento só muda os registros já feitos se você pedir. Totais calculados
  sobre as quantidades consumidas, sem arredondar as parcelas; itens sem um nutriente informado aparecem à parte ("1 item sem
  valor") e, se nenhum informou, o total é "—". **Detalhes nutricionais**: nutrientes do dia comparados com as metas, por
  refeição, distribuição das calorias entre os macronutrientes e médias dos últimos 30 dias. Não há banco de alimentos
  pré-carregado: o app não inventa valores nutricionais (a estrutura para uma tabela de composição licenciada já existe).
- **Água**: registro rápido (+200, +300 e +500 ml) ou de outra quantidade, correção da quantidade e do horário, exclusão, meta
  diária em ml (em Metas diárias), progresso do dia e histórico de 30 dias (dias com registro, média por dia registrado, dias na meta).
- **Balanço energético** (estimativa): metabolismo basal pela equação de Mifflin–St Jeor (peso, altura, idade e sexo do perfil;
  só adultos), energia ativa registrada (relógio, Health Connect, arquivo ou digitada) ou estimada pelo app (treinos e atividades
  pelo Compêndio de Atividades Físicas de 2024; passos fora das atividades pelo estudo CADENCE-Adults), gasto total, consumo e
  saldo do dia e dos últimos 14 dias. Nada é contado duas vezes (o mesmo treino no GymTrack e no relógio entra uma vez; os passos
  de uma caminhada já contada saem da conta) e, quando falta um dado, o app diz qual. A meta de calorias é sempre definida por você.
- **Backup**: exportação completa com **todos os perfis** (.zip com dados, versões, peso, medidas, fotos de evolução, atividade, alimentos, diário alimentar, refeições favoritas, água, configurações, fotos e imagens), salvamento no aparelho
  (Android: `Downloads/GymTrack`; iOS: app Arquivos › No meu iPhone › GymTrack) ou compartilhamento (nuvem, e-mail...),
  restauração validada e **atômica** (com backup de segurança automático antes; aceita também backups de antes dos perfis),
  exportação CSV dos treinos, do peso, da atividade diária, do diário alimentar e da água do perfil em uso.
- **Configurações** (de cada perfil): tema dourado em modo escuro (padrão), claro ou seguindo o sistema, kg ou lb, descanso padrão, incremento de carga, início da semana,
  RPE/RIR, tela ligada, cronômetro, som, vibração, notificações, feedback tátil; dados de exemplo num perfil de exemplo próprio, removível por inteiro.
- **Privacidade**: sem cadastro, login, internet, telemetria ou publicidade — o APK nem solicita permissão de internet;
  no iOS a única permissão com aviso é a galeria de fotos (exercícios personalizados), além das notificações do cronômetro.
  As permissões de leitura do Health Connect são pedidas só quando você liga a integração; os dados lidos ficam no aparelho
  (e no backup que você exportar) e nada é gravado no Health Connect.

## Estrutura

```
GymTrack.sln
├── src/
│   ├── GymTrack.Domain            Entidades, enums e regras puras (volume, 1RM, recordes, versionamento, frequência, recuperação, platô)
│   ├── GymTrack.Application       Casos de uso, contratos (repositórios/UoW), validação, DTOs, textos pt-BR
│   ├── GymTrack.Infrastructure    EF Core + SQLite, migrações, repositórios, seed da biblioteca, mídia, backup
│   ├── GymTrack.Mobile            App .NET MAUI (Android e iOS): Shell, páginas XAML, ViewModels, serviços de plataforma
│   └── GymTrack.Desktop           App para computador (Avalonia): Windows, macOS e Linux
├── tests/
│   ├── GymTrack.UnitTests         Regras de domínio, validação, formatação, comparação
│   ├── GymTrack.IntegrationTests  SQLite real: migrações, perfis, peso, atividade e saúde, versionamento, histórico, recordes, backup
│   └── GymTrack.Desktop.Tests     Interface do computador sem janela: todas as telas nos dois temas, perfis, peso, atividade, navegação
├── tools/                         Scripts de build do APK e dos pacotes para computador (PowerShell e bash)
├── docs/integracoes-saude.md      Health Connect, HealthKit (pendente), Samsung Health, CSV e requisitos da Google Play
├── docs/inteligencia-de-treino.md Recuperação muscular estimada, platô, deload e progressão: regras, limites e exemplos
├── docs/publicacao-google-play.md Passo a passo para publicar na Google Play (não executado)
└── docs/licenses/                 Licenças das fontes, ícones e bibliotecas
```

Detalhes em [ARCHITECTURE.md](ARCHITECTURE.md), [DATABASE.md](DATABASE.md) e [ROADMAP.md](ROADMAP.md).

## Requisitos

- **.NET SDK 10** (LTS) — `global.json` aceita 10.0.100 ou superior (inclusive .NET 11).
- **Workload .NET MAUI para Android**: `dotnet workload install maui-android`
  (ou Visual Studio 2022 17.14+/2026 com a carga de trabalho ".NET Multi-platform App UI").
- **Android SDK** (plataforma 36) e **JDK 17 ou 21** — instalados pelo Visual Studio, ou via
  `dotnet build src/GymTrack.Mobile -t:InstallAndroidDependencies -f net10.0-android -p:AcceptAndroidSDKLicenses=true`.
- Aparelho com **Android 10 (API 29) ou superior**; a integração com o Health Connect exige **Android 14 (API 34) ou superior**
  (no Android 10 a 13, a atividade é digitada ou importada por CSV).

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
dotnet test tests/GymTrack.Desktop.Tests     # GYMTRACK_SCREENSHOTS=pasta salva uma imagem de cada tela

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

Para a **Google Play** (pacote AAB, chave de upload, declaração de apps de saúde, Segurança dos dados e teste fechado), veja
[docs/publicacao-google-play.md](docs/publicacao-google-play.md). O app ainda não foi publicado.

### Instalar no aparelho

1. Copie o APK para o celular (ou `adb install -r GymTrack-1.0.0.apk`).
2. Permita "Instalar apps desconhecidos" para o app usado para abrir o arquivo.
3. Na primeira vez que iniciar um treino, permita as **notificações** (contagem regressiva na tela de bloqueio).

## Versão para computador (Windows, macOS e Linux)

Feita com [Avalonia UI](https://avaloniaui.net) (MIT), porque o .NET MAUI não roda no Linux. Reaproveita
`Domain`, `Application` e `Infrastructure` sem alterações: mesmas regras, mesmo banco SQLite e mesmo backup `.zip`.
As telas foram redesenhadas para monitor (menu lateral, cartões em colunas, mouse e teclado).

```bash
# Rodar a partir do código (só precisa do .NET SDK 10; não usa as cargas de trabalho do MAUI)
dotnet run --project src/GymTrack.Desktop

# Pacotes autocontidos (não exigem .NET instalado) em artifacts/desktop/
bash tools/publish-desktop.sh                 # Linux, macOS ou WSL: win-x64, osx-arm64, osx-x64 e linux-x64
pwsh tools/publish-desktop.ps1                # Windows: só o pacote win-x64
```

| Sistema | Pacote | Como abrir |
|---|---|---|
| Windows 10/11 (64 bits) | `GymTrack-Desktop-<versão>-win-x64.zip` | Extraia e abra `GymTrack.exe`. Sem assinatura digital paga, o SmartScreen pode pedir **Mais informações › Executar assim mesmo** na primeira vez. |
| macOS 14+ (Apple Silicon) | `...-osx-arm64.zip` | Arraste `GymTrack.app` para Aplicativos e, na primeira vez, **botão direito › Abrir**. Se o macOS disser que o app está danificado: `xattr -dr com.apple.quarantine /Applications/GymTrack.app`. |
| macOS 14+ (Intel) | `...-osx-x64.zip` | Igual ao anterior. |
| Linux x64 | `...-linux-x64.tar.gz` | Extraia e rode `./GymTrack/GymTrack`; `./GymTrack/instalar-atalho.sh` cria o atalho no menu. |

- **Dados**: Windows `%LOCALAPPDATA%\GymTrack`, macOS `~/Library/Application Support/GymTrack`,
  Linux `~/.local/share/GymTrack` (a variável `GYMTRACK_DATA_DIR` troca a pasta). Configurações › **Abrir pasta**.
- **Celular ↔ computador**: Configurações › **Exportar backup** em um e **Restaurar backup** no outro
  (o arquivo traz todos os perfis, inclusive fotos e imagens; a restauração substitui os perfis que havia no destino).
  Na primeira abertura, a tela de criar o perfil também oferece **Restaurar um backup**.
  Não há sincronização automática: o app continua 100% offline.
- **Perfis**: o perfil em uso fica no alto do menu lateral; clique nele para trocar de perfil, editar o seu ou gerenciar os perfis.
- **Atalhos**: Ctrl+1…5 (seções), Ctrl+, (configurações), Ctrl+S (salvar), Ctrl+F (buscar), Esc ou Alt+← (voltar);
  no macOS, ⌘ no lugar de Ctrl. O botão "voltar" do mouse também volta.
- **Aviso de fim do descanso**: som gerado pelo próprio app e, com a janela em segundo plano, notificação do sistema
  (macOS e Linux, via `notify-send`) e destaque na barra de tarefas (Windows).
- O macOS não permite gerar `.app` assinado e notarizado sem a conta paga de desenvolvedor da Apple: os binários
  têm assinatura ad hoc (exigida no Apple Silicon), daí o passo do "Abrir" na primeira execução.

## Primeiros passos no app

Na primeira abertura, crie o seu perfil (só o nome é obrigatório) ou restaure um backup. Quem atualiza de uma versão anterior
entra direto no **Perfil principal**, com todos os dados de antes; dê a ele seu nome, uma foto e, se quiser, um PIN.

1. **Meus treinos › +** — crie o programa (ex.: "Hipertrofia — Dezembro de 2026") e marque como ativo.
2. **+ Nova ficha** — "Treino A — Peito e tríceps"; adicione exercícios e configure séries, repetições, carga e descanso.
3. **Início › Iniciar treino** — registre cada série tocando no ✓; o descanso começa automaticamente.
4. **Finalizar** — veja o resumo, comparações e recordes. Consulte tudo depois em **Histórico** e **Evolução**.
5. **Evolução › Corpo › Registrar peso** — acompanhe o peso e, se quiser, a gordura e a composição corporal (de preferência sempre
   nas mesmas condições, por exemplo ao acordar). Em **Medidas** e **Fotos**, registre as circunferências e as fotos de evolução.
6. **Evolução › Atividade** — registre os passos do dia e atividades físicas, ou ligue o Health Connect em
   **Integrações e importação** (no computador: importe um CSV ou restaure um backup do celular).
7. **Evolução › Nutrição › Abrir o diário de hoje** — cadastre os alimentos que você come (valores do rótulo ou de uma tabela de
   composição) e registre as refeições; a água e o balanço energético ficam na mesma seção. As metas de calorias,
   macronutrientes, fibras e água são opcionais e definidas por você em **Metas diárias**.
8. **Configurações › Exportar backup completo** — guarde uma cópia fora do aparelho periodicamente.

Para conhecer o app com dados, use **Carregar exemplo**: é criado um **perfil de exemplo** separado do seu (programa ABC +
8 semanas fictícias de treinos, pesagens e medidas, 30 dias de atividade digitada, 3 atividades físicas e 14 dias de água; nenhum
alimento, porque o app não inventa valores nutricionais), que pode ser removido
por inteiro em Configurações › Dados de exemplo.

## Licenças de terceiros

Inter (SIL OFL 1.1), Material Design Icons (Apache 2.0), SQLitePCLRaw (Apache 2.0), SQLite (domínio público),
.NET MAUI / Avalonia / EF Core / CommunityToolkit / LiveCharts2 / SkiaSharp (MIT). Os pacotes para computador levam os textos
das licenças e a lista de componentes na pasta `licencas/` (`src/GymTrack.Desktop/Packaging/AVISOS-DE-TERCEIROS.txt`).
As imagens dos exercícios vêm do Everkinetic (CC BY-SA 4.0) e do Wikimedia Commons (CC BY, CC BY-SA, CC0 ou domínio público), adaptadas e redistribuídas sob a mesma licença (os GIFs animados juntam os dois quadros que o Everkinetic publica para cada exercício e são gerados por `tools/gifs-everkinetic.py`); autor, licença e fonte de cada uma em [docs/licenses/imagens-exercicios.md](docs/licenses/imagens-exercicios.md). Sete exercícios ainda usam placeholders próprios (veja "Imagens dos exercícios" em [ARCHITECTURE.md](ARCHITECTURE.md)).
