# Publicar o GymTrack na Google Play

Guia de referência para quando o dono do projeto decidir publicar. **Nenhum destes passos foi feito**: criar a conta de
desenvolvedor (paga), publicar a política de privacidade e enviar o app são decisões dele. As regras foram conferidas nas páginas
oficiais em 20/12/2026 e mudam com frequência: confira cada link antes de seguir.

Este guia vale para o app como ele é hoje (offline, sem conta e sem servidor). Um servidor ou login mudaria a permissão
`INTERNET`, o formulário de Segurança dos dados e a política de privacidade.

O servidor da sincronização opcional já existe no repositório (etapa S2, [sincronizacao.md](sincronizacao.md)), mas o app
ainda não o usa e ele não foi publicado. Quando a sincronização entrar no app (S3), este guia muda. A página de exclusão de
conta que a Google Play exige é a `/excluir-conta/` do próprio servidor.

## 1. Antes de começar

- **Conta de desenvolvedor**: taxa única de US$ 25, maior de 18 anos, documento oficial e cartão de crédito no nome legal (cartão
  pré-pago não é aceito) e confirmação de acesso a um aparelho Android pelo app Play Console.
  <https://support.google.com/googleplay/android-developer/answer/6112435>
- **Conta pessoal criada depois de 13/11/2023**: antes da produção, é obrigatório um **teste fechado com pelo menos 12 testadores
  inscritos por 14 dias seguidos**; depois vem o pedido de acesso à produção (revisão em geral de até 7 dias). O teste interno não
  conta para essa exigência. <https://support.google.com/googleplay/android-developer/answer/14151465>
- **Verificação de desenvolvedor do Android**: no Brasil, desde 30/09/2026, aparelhos certificados exigem apps de desenvolvedores
  verificados, também fora da Play; apps criados no Play Console têm o pacote registrado automaticamente. Isso pode afetar a
  instalação manual do APK (seção "Instalar no aparelho" do README). <https://developer.android.com/developer-verification>
- **API alvo**: desde 31/08/2026, apps novos e atualizações precisam mirar a API 36. O projeto (`net10.0-android`) já gera
  `targetSdkVersion=36` (conferido no manifesto do Release). <https://developer.android.com/google/play/requirements/target-sdk>
- **Nome do pacote**: o app usa `com.gymtrack.app` (`ApplicationId` em `src/GymTrack.Mobile/GymTrack.Mobile.csproj`). Na Play o
  nome do pacote é único e não muda depois do primeiro envio; se já estiver em uso, troque o `ApplicationId` antes. Um pacote
  novo é outro app no aparelho: os dados passam pelo backup completo (exportar no antigo, restaurar no novo).
- **Versão**: `ApplicationVersion` (código da versão, hoje 1) precisa aumentar a cada envio; `ApplicationDisplayVersion` (hoje
  1.0.0) é o texto mostrado na loja.

## 2. Chave de upload e assinatura

A Play exige o **Play App Signing**: a Google guarda a chave que assina o app instalado pelas pessoas, e você assina cada envio
com uma **chave de upload** própria, válida até depois de 22/10/2033. Se a chave de upload for perdida, dá para pedir a
redefinição na Play Console. <https://developer.android.com/studio/publish/app-signing>

```bash
keytool -genkeypair -v -keystore gymtrack-upload.keystore -alias gymtrack-upload -keyalg RSA -keysize 2048 -validity 10000
```

Guarde o arquivo e as senhas fora do repositório (o `.gitignore` já ignora `*.keystore` e `*.jks`) e com cópia segura.

> O APK instalado hoje à mão é assinado com outra chave (a de depuração do SDK). O Android não atualiza um app com assinatura
> diferente: antes de instalar a versão da Play, **exporte o backup completo** em Configurações, desinstale o APK, instale pela
> Play e restaure o backup.

## 3. Gerar o pacote para a Play (AAB)

A Play recebe Android App Bundle (`.aab`), não APK. As senhas vão em arquivos (com o AAB, o prefixo `env:` não funciona):

```bash
dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release \
  -p:AndroidPackageFormats=aab \
  -p:AndroidKeyStore=true \
  -p:AndroidSigningKeyStore=/caminho/gymtrack-upload.keystore \
  -p:AndroidSigningKeyAlias=gymtrack-upload \
  -p:AndroidSigningKeyPass=file:/caminho/senha-chave.txt \
  -p:AndroidSigningStorePass=file:/caminho/senha-keystore.txt \
  -p:ApplicationVersion=2 -p:ApplicationDisplayVersion=2.0.0
```

Saída: `src/GymTrack.Mobile/bin/Release/net10.0-android/publish/com.gymtrack.app-Signed.aab`. O comando foi conferido em
21/12/2026 com uma chave descartável (depois apagada): gerou o AAB assinado, com cerca de 64 MB, bibliotecas arm64 e x86_64,
código de versão 2 e sem a permissão `INTERNET`.
Antes de enviar, confira em `src/GymTrack.Mobile/obj/Release/net10.0-android/android/AndroidManifest.xml` que não há
`android.permission.INTERNET` (o build Debug tem, por causa do depurador; o Release não pode ter).
<https://learn.microsoft.com/dotnet/maui/android/deployment/publish-cli>

## 4. Ficha da loja e conteúdo do app

Na Play Console, em **Ficha da loja principal** e **Conteúdo do app**:

- **Ficha**: nome, descrições curta e completa em português, ícone 512 × 512, gráfico de destaque 1024 × 500 e capturas de tela
  do celular. Na descrição, diga que o app **não é um dispositivo médico** e que decisões de saúde devem ser tomadas com um
  profissional (exigência da política de apps de saúde).
  <https://support.google.com/googleplay/android-developer/answer/16679511>
- **Classificação do conteúdo** (questionário), **público-alvo** (o app não é voltado a crianças), **anúncios** (não tem) e
  **acesso ao app** (tudo funciona sem login; o PIN é opcional e criado pela própria pessoa).
- **Segurança dos dados**: o formulário é obrigatório mesmo para apps que não coletam nada. Dados processados só no aparelho não
  contam como coletados; o GymTrack não envia nada a servidores (não tem internet). Exportações que a própria pessoa faz para um
  app que ela escolhe (backup, CSV) são ação dela; confira as definições de "coleta" e "compartilhamento" na página oficial antes
  de responder. <https://support.google.com/googleplay/android-developer/answer/10787469>
- **Apps de saúde** (declaração exigida de quem lê o Health Connect): categorias de atividade e condicionamento físico e, desde a
  fase 4 (diário alimentar, água e balanço energético), de nutrição e controle de peso — confira os nomes exatos no formulário —,
  e a justificativa de cada permissão. Refaça a declaração sempre que mudar os tipos de dados ou o uso deles.
  <https://support.google.com/googleplay/android-developer/answer/14738291> ·
  <https://developer.android.com/health-and-fitness/guides/health-connect/publish/request-access>

  | Permissão | Justificativa sugerida |
  |---|---|
  | `READ_STEPS` | Mostrar os passos de cada dia, as médias e os dias em que a meta pessoal de passos foi alcançada, e estimar a energia gasta caminhando no balanço energético |
  | `READ_DISTANCE` | Mostrar a distância percorrida no dia e em cada atividade física |
  | `READ_ACTIVE_CALORIES_BURNED` | Mostrar a energia ativa do dia e de cada atividade física e usá-la no gasto estimado do balanço energético |
  | `READ_EXERCISE` | Listar as atividades físicas registradas em outros apps, sinalizar as que coincidem com um treino do GymTrack e contá-las uma vez só no balanço energético |
  | `READ_WEIGHT` | Incluir as pesagens no histórico de peso e na tendência e estimar o metabolismo basal |
  | `READ_BODY_FAT`, `READ_LEAN_BODY_MASS` | Mostrar a composição corporal no histórico do corpo |
  | `READ_HEART_RATE`, `READ_RESTING_HEART_RATE` | Mostrar a frequência cardíaca média e de repouso de cada dia |
  | `READ_HEALTH_DATA_HISTORY` | Importar o histórico anterior, só quando a pessoa pede em "Importar histórico" (exigência específica desta permissão ainda não conferida) |

- **Serviço em primeiro plano** (cronômetro de descanso, tipo `specialUse`): apps para o Android 14 ou mais novo declaram
  cada tipo de serviço em primeiro plano em **Conteúdo do app**. A declaração pede a descrição da função, o efeito de adiá-la
  ou interrompê-la e um vídeo mostrando como a pessoa a inicia, e o tipo `specialUse` é revisado caso a caso. No GymTrack, a
  pessoa conclui uma série e o descanso começa. A contagem fica na notificação e na tela de bloqueio, e o fim do descanso é
  avisado com som ou vibração. Adiado, o aviso chegaria atrasado. O manifesto já traz a explicação em
  `PROPERTY_SPECIAL_USE_FGS_SUBTYPE`. <https://support.google.com/googleplay/android-developer/answer/13392821>
- **Lembretes** (fase 7):
  - Usam alarmes inexatos, então não há declaração de alarme exato: `USE_EXACT_ALARM` e `SCHEDULE_EXACT_ALARM` não são
    pedidas.
  - `RECEIVE_BOOT_COMPLETED` é uma permissão comum, concedida sem pedido à pessoa. Serve só para reagendar os lembretes
    depois de religar o aparelho.
  - As notificações continuam pedidas pela `POST_NOTIFICATIONS`.
- **Política de privacidade**: URL pública e ativa (não PDF, sem bloqueio por país), informada na ficha e mostrada no app, com o
  mesmo conteúdo exibido pelo Health Connect, quem é o responsável pelo app e um contato para dúvidas de privacidade. O texto já
  está no app (`HealthPrivacyText`, em Integrações e na tela aberta pelo Health Connect); falta publicá-lo numa página, o que é
  publicação externa e depende de autorização (decisão D16).

## 5. Testes e produção

1. **Teste interno** (opcional, rápido): para conferir o pacote enviado em alguns aparelhos.
2. **Teste fechado**: pelo menos 12 testadores inscritos pelo link do teste por 14 dias seguidos (contas pessoais novas). Use o
   período para conferir o Health Connect num Android 14+, o backup e a restauração, o cronômetro com a tela bloqueada e os
   lembretes (horário com a economia de bateria ligada, depois de religar o aparelho e o toque que abre a tela certa).
3. **Acesso à produção**: pedido na Play Console, com as respostas sobre o teste; depois da aprovação, publique a versão.

## 6. Atualizações

- Aumente `ApplicationVersion` em cada envio e assine com a mesma chave de upload.
- Mudou um tipo de dado de saúde lido? Atualize a declaração de apps de saúde, o texto de `HealthPrivacyText` e a página da
  política. Mudou o que sai do aparelho? Atualize a Segurança dos dados.
- Migrações do banco continuam preservando os dados de quem atualiza (veja DATABASE.md); faça um backup antes de testar uma
  versão nova no seu próprio aparelho.
