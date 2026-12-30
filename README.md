# GymTrack — Gerenciador Pessoal de Treinos

Aplicativo Android e iOS (.NET MAUI) para gerenciar programas de musculação, executar treinos registrando cada série,
acompanhar a evolução e guardar **anos de histórico** com segurança — 100% offline. A sincronização opcional entre aparelhos,
cifrada de ponta a ponta, só existe num build com o endereço do servidor, que ainda não foi publicado.
Feito só para celular: o Android vem primeiro e o iOS continua compatível. A antiga versão para computador foi
descontinuada — veja [Quem usava o app para computador](#quem-usava-o-app-para-computador).

## Funcionalidades

- **Perfis locais**: várias pessoas no mesmo aparelho, cada uma com os próprios programas, treinos, histórico,
  recordes, favoritos, observações, exercícios personalizados e preferências (a biblioteca de exercícios é compartilhada).
  Nome, foto, nascimento (idade calculada), sexo biológico, altura, objetivo (emagrecimento, hipertrofia, ganho de peso,
  manutenção, condicionamento físico), experiência com musculação, unidade de peso e peso inicial opcionais;
  **metas diárias** opcionais (passos, calorias, proteína, carboidratos, gorduras, fibras e água) e **resumo do perfil**
  (dados pessoais, metas, corpo e treino); **PIN opcional** com código de recuperação;
  troca rápida (pelo avatar no Início) e "Perguntar o perfil ao abrir" para aparelhos
  compartilhados. O PIN protege as telas do perfil, não o arquivo do banco.
- **Início configurável**: treino em andamento e **cartões** que cada perfil liga, desliga e põe na ordem que quiser —
  próximo treino (programa ativo, sugestão por dias agendados ou rodízio A→B→C e escolha manual de qualquer ficha), treino
  do dia (com a fase do ciclo), resumo, último treino, frequência (16 semanas), recordes recentes, evolução de cargas,
  passos, calorias consumidas, calorias ativas, saldo energético (estimativa), consumo de água (com registro rápido), peso
  atual, evolução corporal e recuperação muscular (estimativa). O **Resumo** mostra de 1 a 6 informações prioritárias
  escolhidas por você. O padrão é o Início de sempre; os cartões novos começam desligados para não sobrecarregar a tela.
- **Relatórios** (em Evolução): semanal, mensal e anual, com treinos, consistência, séries por grupo muscular, recordes,
  evolução de força, atividade, alimentação, água, corpo e medidas e metas diárias, comparados com o período anterior (no
  período em andamento, com o mesmo número de dias). Exportação em **PDF** (gerado no próprio app, com a fonte embutida,
  texto pesquisável e marcação para leitores de tela) e em **CSV** (números abertos, campo vazio quando não há registro).
- **Lembretes** (opcionais, por perfil, todos desligados de início): treino (nos dias escolhidos ou nos dias das fichas),
  água (de 2 em 2 a de 4 em 4 horas, no máximo 8 por dia), registro de peso, café da manhã, almoço e jantar e resumo
  semanal. Um lembrete não aparece quando já não faz sentido (treino feito, meta de água atingida, peso ou refeição já
  registrados) e o toque abre a tela certa. Avisos agendados no próprio aparelho, no máximo 60 em 7 dias, renovados a cada
  abertura do app; perfis com PIN recebem um texto genérico. Regras em
  [docs/inicio-relatorios-lembretes.md](docs/inicio-relatorios-lembretes.md).
- **Acessibilidade**: títulos marcados para a navegação do TalkBack e do VoiceOver, ícones decorativos fora da leitura,
  setas de melhora/piora e marcas de recorde faladas, gráficos e calendário descritos em texto, campos com dica falada
  ("Carga em kg, série 2"), chips que dizem se estão selecionados e áreas de toque de pelo menos 44 de altura nos controles
  do treino. Temas claro e escuro em todas as telas.
- **Meus treinos**: programas (nome, descrição, objetivo, datas, observações, status ativo/inativo/arquivado);
  criar, editar, duplicar, ativar (apenas um ativo — garantido também no banco), arquivar, desarquivar e excluir com dupla confirmação.
- **Fichas**: exercícios, ordem (arrastar-e-soltar ou setas), séries, aquecimento, faixa de repetições ou duração, carga sugerida,
  descanso, observações, dias da semana, grupos musculares e duração estimada.
  **Bi-sets, supersets, tri-sets e circuitos**: agrupe exercícios vizinhos (A1, A2…), feitos em sequência com o descanso só no
  fim de cada rodada; separe ou reordene quando quiser.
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
  Nos grupos, o app indica o próximo exercício da rodada e só descansa no fim dela; dá para juntar ou separar exercícios só no
  treino do dia. **Trocar exercício (só neste treino)**: sugestões do mesmo grupo muscular ordenadas por músculos secundários,
  equipamento, tipo, lateralidade, favoritos e o seu histórico (inclusive as trocas que você já fez), ou qualquer exercício pela
  busca; a ficha não muda e o histórico guarda o exercício feito e qual ele substituiu.
  **Aquecimento e anilhas**: séries de aquecimento calculadas em percentuais da carga (aplicáveis ao treino com um toque) e as
  anilhas de cada lado da barra, com desenho; barra, anilhas disponíveis, etapas e descanso do aquecimento configuráveis por perfil.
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
- **Periodização** (em Meus treinos): ciclos em fases seguidas — adaptação, hipertrofia, força, intensificação, recuperação e
  deload —, cada uma com semanas, programa associado (sem ativá-lo sozinho) e observações; calendário por semana com a de hoje e os
  treinos feitos, encerrar antes, retomar e histórico de ciclos. Regras em [docs/recursos-avancados.md](docs/recursos-avancados.md).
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
- **Fotos de evolução**: importadas da galeria, com data, ângulo (frente, lado, costas) e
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
  No iPhone (HealthKit) e no Android 10 a 13 a integração ainda não está disponível: use o CSV.
  Detalhes em [docs/integracoes-saude.md](docs/integracoes-saude.md).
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
  RPE/RIR, tela ligada, cronômetro, som, vibração, notificações, feedback tátil, tela inicial e lembretes; dados de exemplo num perfil de exemplo próprio, removível por inteiro.
- **Sincronização entre aparelhos** (opcional, desligada por padrão, só no build com servidor): o mesmo perfil em mais de um
  celular, com uma conta que é só uma chave (sem e-mail, senha ou login) e os dados cifrados no aparelho antes de sair. O
  servidor guarda só o que não consegue ler. A sincronização roda ao abrir o app, ao terminar um treino e no botão
  "Sincronizar agora"; dá para ver os aparelhos, desligar e excluir a conta. Veja [docs/sincronizacao.md](docs/sincronizacao.md).
- **Privacidade**: sem cadastro, login, telemetria ou publicidade. O build padrão não usa internet: o APK nem solicita a
  permissão. No build com sincronização, a rede serve só para ela, e só depois que você a liga num perfil;
  no iOS a única permissão com aviso é a galeria de fotos (exercícios personalizados), além das notificações do cronômetro
  e dos lembretes. No Android, os lembretes usam alarmes comuns (sem a permissão de alarme exato) e a permissão de reagendar
  depois de religar o aparelho.
  As permissões de leitura do Health Connect são pedidas só quando você liga a integração; os dados lidos ficam no aparelho
  (e no backup que você exportar) e nada é gravado no Health Connect.

## Estrutura

```
GymTrack.sln
├── src/
│   ├── GymTrack.Domain            Entidades, enums e regras puras (volume, 1RM, recordes, versionamento, frequência, recuperação, platô)
│   ├── GymTrack.Application       Casos de uso, contratos (repositórios/UoW), validação, DTOs, textos pt-BR
│   ├── GymTrack.Infrastructure    EF Core + SQLite, migrações, repositórios, seed da biblioteca, mídia, backup, PDF dos relatórios
│   ├── GymTrack.Mobile            App .NET MAUI (Android e iOS): Shell, páginas XAML, ViewModels, serviços de plataforma
│   └── GymTrack.Server            Servidor da sincronização (ASP.NET Core + PostgreSQL), fora do app; ainda não publicado
├── tests/
│   ├── GymTrack.UnitTests         Regras de domínio, validação, formatação, comparação
│   ├── GymTrack.IntegrationTests  SQLite real: migrações, perfis, peso, atividade e saúde, versionamento, histórico, recordes, backup, relatórios, lembretes, sincronização
│   └── GymTrack.Server.Tests      Servidor contra um PostgreSQL local, e o cálculo da página de exclusão de conta em Node
├── tools/                         Scripts de build do APK (PowerShell e bash) e gerador dos GIFs dos exercícios
├── render.yaml                    Blueprint do Render para publicar o servidor (imagem em src/GymTrack.Server/Dockerfile)
├── docs/integracoes-saude.md      Health Connect, HealthKit (pendente), Samsung Health, CSV e requisitos da Google Play
├── docs/inteligencia-de-treino.md Recuperação muscular estimada, platô, deload e progressão: regras, limites e exemplos
├── docs/recursos-avancados.md     Bi-sets e supersets, troca de exercício, aquecimento, anilhas e periodização
├── docs/inicio-relatorios-lembretes.md  Início configurável, relatórios (PDF e CSV), lembretes e acessibilidade
├── docs/publicacao-google-play.md Passo a passo para publicar na Google Play (não executado)
├── docs/sincronizacao.md          Sincronização opcional entre aparelhos: documentos, cifra, servidor e motor do app
└── docs/licenses/                 Licenças das fontes, ícones e bibliotecas
```

Detalhes em [ARCHITECTURE.md](ARCHITECTURE.md), [DATABASE.md](DATABASE.md) e [ROADMAP.md](ROADMAP.md).

## Requisitos

- **.NET SDK 10** (LTS) — `global.json` aceita 10.0.100 ou superior (inclusive .NET 11).
- **Workload .NET MAUI para Android**: `dotnet workload install maui-android`
  (ou Visual Studio 2022 17.14+/2026 com a carga de trabalho ".NET Multi-platform App UI").
- **Android SDK** (plataforma 36) e **JDK 17 ou 21** — instalados pelo Visual Studio, ou por este comando, que baixa os dois
  nas pastas indicadas (o JDK só vem com `JavaSdkDirectory`; os avisos XA5300 da primeira vez são esperados):
  `dotnet build src/GymTrack.Mobile -t:InstallAndroidDependencies -f net10.0-android -p:AndroidSdkDirectory=<pasta do SDK> -p:JavaSdkDirectory=<pasta do JDK> -p:AcceptAndroidSDKLicenses=true`.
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
# Servidor da sincronização: precisa de um PostgreSQL 15+ (veja docs/sincronizacao.md, seção 11). Com a variável, os testes
# de integração também ligam dois aparelhos de teste ao servidor real.
GYMTRACK_TEST_PG='Host=localhost;Username=…;Password=…;Database=postgres' dotnet test tests/GymTrack.Server.Tests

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

O APK é o arquivo de instalação do Android: com ele, o app vai para o celular sem passar pela Google Play. O build padrão
é 100% offline, e o APK nem pede a permissão de internet.

**No Windows, do zero.** Uma vez só:

1. Num PowerShell aberto como administrador:

   ```powershell
   winget install Microsoft.DotNet.SDK.10
   winget install Git.Git
   winget install Microsoft.PowerShell
   ```

2. Feche esse terminal e abra outro como administrador, para o `dotnet` passar a valer. Nele, rode
   `dotnet workload install maui-android`.
3. Num terminal comum, sem administrador, para a pasta do repositório ficar com o seu usuário:

   ```powershell
   git clone https://github.com/ArthurDevSN/GymApp.git C:\GymApp
   cd C:\GymApp
   dotnet build src/GymTrack.Mobile -t:InstallAndroidDependencies -f net10.0-android -p:AndroidSdkDirectory=C:\Android\sdk -p:JavaSdkDirectory=C:\Android\jdk -p:AcceptAndroidSDKLicenses=true
   ```

   O último comando baixa o Android SDK e o JDK, que ocupam cerca de 800 MB, nas pastas indicadas. Uma pasta curta, como
   `C:\GymApp`, evita o limite de tamanho de caminho do Windows nos builds do Android.

Com o Visual Studio 2026 e a carga de trabalho ".NET Multi-platform App UI", o workload, o SDK e o JDK já vêm instalados,
e os parâmetros `-AndroidSdk` e `-JavaSdk` abaixo não são necessários.

A cada APK, na pasta do repositório:

```powershell
git pull
pwsh tools/build-apk.ps1 -AndroidSdk C:\Android\sdk -JavaSdk C:\Android\jdk
```

O script roda os testes, gera o APK e o copia para `artifacts\GymTrack-1.0.0.apk`; o primeiro build leva alguns minutos.
Se um teste ou o build falhar, ele para ali e não copia nada. Sem o PowerShell 7, use o do Windows:
`powershell -ExecutionPolicy Bypass -File tools\build-apk.ps1 -AndroidSdk …`.

**Linux e macOS.** Com o .NET 10 SDK, o workload, o Android SDK e o JDK (veja [Requisitos](#requisitos)):

```bash
tools/build-apk.sh "$ANDROID_HOME" "$JAVA_HOME"
```

Ou diretamente:

```bash
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release
# Saída: src/GymTrack.Mobile/bin/Release/net10.0-android/publish/com.gymtrack.app-Signed.apk
```

### Assinatura

O Android só atualiza um app com um APK assinado pela **mesma chave**. Com outra chave, ele recusa a atualização, e a
saída é desinstalar, o que apaga os dados.

- Sem nada a mais, o APK sai assinado com a **chave de depuração** do computador que o gerou. Ela serve enquanto você gerar
  sempre no mesmo computador.
- Para manter o app por anos, crie uma **chave própria** uma vez. Os scripts pedem a senha logo no início (ou a leem de
  `GYMTRACK_KEY_PASS`) e a passam ao build por uma variável de ambiente, fora da linha de comando.

```powershell
# Windows (o keytool vem com o JDK)
mkdir C:\chaves
C:\Android\jdk\bin\keytool.exe -genkeypair -v -keystore C:\chaves\gymtrack.keystore -alias gymtrack -keyalg RSA -keysize 2048 -validity 10000
pwsh tools/build-apk.ps1 -AndroidSdk C:\Android\sdk -JavaSdk C:\Android\jdk -KeystorePath C:\chaves\gymtrack.keystore
```
```bash
# Linux/macOS
mkdir -p ~/chaves
"$JAVA_HOME/bin/keytool" -genkeypair -v -keystore ~/chaves/gymtrack.keystore -alias gymtrack -keyalg RSA -keysize 2048 -validity 10000
GYMTRACK_KEYSTORE=~/chaves/gymtrack.keystore tools/build-apk.sh "$ANDROID_HOME" "$JAVA_HOME"
```

O `keytool` pede a senha e os dados do certificado (nome e organização podem ser os seus). Direto pelo `dotnet publish`,
passe a senha do mesmo jeito (`env:` lê a senha de uma variável de ambiente):

```bash
read -rsp "Senha da chave: " GYMTRACK_KEY_PASS && export GYMTRACK_KEY_PASS
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release -p:AndroidKeyStore=true \
  -p:AndroidSigningKeyStore=$HOME/chaves/gymtrack.keystore -p:AndroidSigningKeyAlias=gymtrack \
  -p:AndroidSigningKeyPass=env:GYMTRACK_KEY_PASS -p:AndroidSigningStorePass=env:GYMTRACK_KEY_PASS
```

Se a assinatura falhar (com a senha errada, por exemplo), apague
`src/GymTrack.Mobile/bin/Release/net10.0-android/*-Signed.apk` antes de tentar de novo. O build deixa ali um APK sem
assinatura, que a tentativa seguinte daria por pronto, e o celular não o instala. Os scripts já apagam esse arquivo.

> Guarde o `.keystore` e a senha com segurança, fora do repositório e com uma cópia fora do computador. Sem eles, a próxima
> versão não instala por cima. Trocar a chave obriga a desinstalar o app: **faça um backup completo antes**, pela tela de
> Configurações.

Para a **Google Play** (pacote AAB, chave de upload, declaração de apps de saúde, Segurança dos dados e teste fechado), veja
[docs/publicacao-google-play.md](docs/publicacao-google-play.md). O app ainda não foi publicado.

**Build com sincronização.** Sem nada a mais, o APK é 100% offline. Para incluir a sincronização entre aparelhos, passe o
endereço do servidor (só `https://`, na raiz) ao `dotnet publish` (os scripts não aceitam esse parâmetro):

```bash
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release -p:GymTrackSyncServer=https://sync.exemplo.com.br/
```

Esse build pede a permissão de internet e mostra a tela de sincronização. Ele só serve depois que um servidor for publicado
(etapa S4). O passo a passo para o plano grátis do Render, com o banco no Neon, está na seção 14 de
[docs/sincronizacao.md](docs/sincronizacao.md).

### Instalar no celular (sem a Google Play)

**Pelo cabo, com o ADB.** A verificação de desenvolvedor do Android (abaixo) não muda esse caminho, que também serve para
atualizar.

1. No celular, ligue as **Opções do desenvolvedor**: toque 7 vezes em **Número da versão**, em Configurações › Sobre o
   telefone (nos Samsung, em **Número de compilação**, dentro de Sobre o telefone › Informações do software). Depois, em
   Opções do desenvolvedor, ligue a **Depuração USB**.
2. Ligue o celular ao computador com um cabo de dados e aceite o pedido "Permitir depuração USB?".
3. No computador, na pasta do repositório:

   ```powershell
   C:\Android\sdk\platform-tools\adb.exe install -r artifacts\GymTrack-1.0.0.apk
   ```

   O `adb` fica na pasta `platform-tools` do Android SDK (no Linux e no macOS,
   `"$ANDROID_HOME/platform-tools/adb" install -r artifacts/GymTrack-1.0.0.apk`). O `-r` atualiza o app sem apagar os
   dados.

Se o `adb` não encontrar o celular no Windows (o comando `adb.exe devices` lista os aparelhos ligados), instale o driver USB
do fabricante (na Samsung, o "Samsung Android USB Driver").

**Pelo arquivo.** Copie o APK para o celular (pelo cabo, no modo de transferência de arquivos), abra-o no gerenciador de
arquivos e permita "Instalar apps desconhecidos" para esse app. Se o Play Protect avisar que não conhece o app, escolha
instalar mesmo assim.

**Samsung.** O **Bloqueador automático** (Configurações › Segurança e privacidade › Bloqueador automático) barra apps de
fora das lojas e comandos pelo cabo USB, inclusive os do ADB. Desligue-o para instalar e ligue de novo depois.

**Verificação de desenvolvedor do Android.** Conferido em 30/12/2026, nas páginas do Google:

- desde 30/09/2026, no Brasil, os aparelhos certificados conferem se o desenvolvedor é verificado nas instalações feitas
  pelas lojas participantes (Google Play, Galaxy Store e outras). Um APK instalado por fora ainda não é afetado;
- o ADB continua igual;
- em 2027, a verificação se expande pelo mundo a partir de janeiro, começando pelas lojas, e chega aos poucos, ao longo de
  vários meses, a todas as formas de instalação.

Quando ela chegar ao seu aparelho para os APKs de fora, as saídas são três: o ADB; o "fluxo avançado" do Android, que se liga
uma vez (pede o modo de desenvolvedor e um dia de espera) e depois mostra um aviso a cada instalação; ou registrar o app numa
conta gratuita de distribuição limitada, para até 50 aparelhos e sem documento de identidade. Detalhes em
<https://developer.android.com/developer-verification>.

**Atualizar.** Instale o APK novo por cima do antigo (`adb install -r` ou abrindo o arquivo). Com a mesma chave, os dados
continuam. Com outra chave, o Android recusa. Nesse caso:

1. no app, use **Configurações › Exportar backup completo** e guarde o `.zip` fora do celular;
2. desinstale o app e instale o APK novo;
3. na primeira tela, toque em **Restaurar um backup** e escolha o `.zip`.

O app não usa o backup automático do Android: desinstalar sem um backup apaga tudo.

Na primeira vez que iniciar um treino, permita as **notificações** (contagem regressiva na tela de bloqueio).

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
   **Integrações e importação**.
7. **Evolução › Nutrição › Abrir o diário de hoje** — cadastre os alimentos que você come (valores do rótulo ou de uma tabela de
   composição) e registre as refeições; a água e o balanço energético ficam na mesma seção. As metas de calorias,
   macronutrientes, fibras e água são opcionais e definidas por você em **Metas diárias**.
8. **Configurações › Exportar backup completo** — guarde uma cópia fora do aparelho periodicamente.

Para conhecer o app com dados, use **Carregar exemplo**: é criado um **perfil de exemplo** separado do seu (programa ABC com
um bi-set e um superset, um ciclo de 12 semanas, 8 semanas fictícias de treinos, pesagens e medidas, 30 dias de atividade digitada, 3 atividades físicas e 14 dias de água; nenhum
alimento, porque o app não inventa valores nutricionais), que pode ser removido
por inteiro em Configurações › Dados de exemplo.

## Quem usava o app para computador

A versão para computador (Windows, macOS e Linux, em Avalonia UI) foi descontinuada e saiu do repositório; o código
continua no histórico do git (o último commit com ela é o `f874c4f`). O formato do backup é o mesmo do celular, então os
dados passam para o aparelho sem conversão:

1. No app para computador: Configurações › **Exportar backup** (o `.zip` traz todos os perfis, fotos e imagens).
2. Copie o arquivo para o celular e, no GymTrack, use Configurações › **Restaurar backup** (ou, na primeira abertura,
   **Restaurar um backup**). A restauração substitui os perfis que havia no aparelho: se já usa o app no celular,
   exporte antes um backup dele.

A remoção não apaga nada no computador: o banco e as fotos continuam na pasta de dados de lá
(Windows `%LOCALAPPDATA%\GymTrack`, macOS `~/Library/Application Support/GymTrack`, Linux `~/.local/share/GymTrack`).

## Licenças de terceiros

Inter (SIL OFL 1.1), Material Design Icons (Apache 2.0), SQLitePCLRaw (Apache 2.0), SQLite (domínio público),
.NET MAUI / EF Core / CommunityToolkit / LiveCharts2 / SkiaSharp (MIT). No app, em Configurações › Licenças e créditos;
os textos das licenças ficam em [docs/licenses](docs/licenses).
A fonte Inter também vai embutida, só com os caracteres usados, nos relatórios em PDF (a OFL permite embutir a fonte em
documentos). O ícone dos lembretes na barra do Android é o glifo `bell-outline` do Material Design Icons, o mesmo da fonte
de ícones do app, convertido em vetor.
As imagens dos exercícios vêm do Everkinetic (CC BY-SA 4.0) e do Wikimedia Commons (CC BY, CC BY-SA, CC0 ou domínio público), adaptadas e redistribuídas sob a mesma licença (os GIFs animados juntam os dois quadros que o Everkinetic publica para cada exercício e são gerados por `tools/gifs-everkinetic.py`); autor, licença e fonte de cada uma em [docs/licenses/imagens-exercicios.md](docs/licenses/imagens-exercicios.md). Sete exercícios ainda usam placeholders próprios (veja "Imagens dos exercícios" em [ARCHITECTURE.md](ARCHITECTURE.md)).
