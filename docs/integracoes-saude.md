# Integrações de saúde

Como o GymTrack lê dados de atividade e corpo de outras fontes, o que já funciona e o que depende de algo externo.
Regras de dados em [DATABASE.md](../DATABASE.md) ("Atividade e saúde"); arquitetura em [ARCHITECTURE.md](../ARCHITECTURE.md).

## Situação

| Fonte | Situação | Onde está |
|---|---|---|
| Digitado no app | Pronto (celular e computador) | Evolução › Atividade |
| Arquivo CSV | Pronto (importar e exportar, celular e computador) | Evolução › Atividade › Integrações e importação |
| Health Connect, Android 14 ou mais novo | **Implementado e compilado** (só leitura). Coberto por testes com uma plataforma falsa; **ainda não executado num aparelho real** | `Platforms/Android/HealthConnectProvider.cs` |
| Health Connect, Android 10 a 13 | Não suportado: a tela explica e oferece o CSV | `HealthConnect.CreateProvider` |
| Samsung Health / Galaxy Watch | Pelo Health Connect, quando o Samsung Health está configurado para compartilhar com ele | sem código próprio |
| HealthKit (app Saúde do iPhone) | **Não implementado**: exige Mac com Xcode, conta Apple e iPhone para compilar e testar | `MauiProgram.cs` registra o provedor indisponível |
| App para computador | Não lê plataformas; os dados importados no celular chegam pelo backup, só leitura | `Composition.cs` |

## Fluxo no celular (Android 14+)

1. **Evolução › Atividade › Integrações e importação** mostra o estado: indisponível, não ligado, ligado, ligado em outro
   aparelho (backup restaurado; aqui ainda não) ou já ligado a outro perfil deste aparelho.
2. **Ligar**: a pessoa escolhe as categorias; só então o sistema mostra o pedido de permissões do Health Connect. Ficam ligadas as
   categorias escolhidas **e** concedidas (uma categoria com duas permissões só conta com as duas).
3. **Atualização**: ao entrar no perfil e ao voltar ao app (em segundo plano, no mínimo a cada 15 minutos) e no botão
   "Atualizar agora". Relê os últimos 30 dias e espelha esse período; depois de uma ausência, recupera os dias desde a última
   leitura completa (até 365 dias), sem apagar nada neles.
4. **Importar histórico** (último ano, 2 ou 5 anos): pede a permissão de histórico só nesse momento. Lê em blocos de 30 dias, do
   mais recente para o mais antigo, com progresso. Só acrescenta e atualiza.
5. **Gerenciar permissões** abre a tela do próprio Health Connect. **Desligar** pergunta se os dados importados ficam ou saem.
   **Apagar dados importados** remove só o que veio do Health Connect (o digitado e o de arquivo ficam).
6. **Registro de importações**: cada atualização, histórico ou arquivo, com o que entrou, mudou, saiu ou foi ignorado.

## Categorias e permissões

Todas de leitura; nada é gravado no Health Connect.

| Categoria | Permissões (`android.permission.health.…`) | Entra como |
|---|---|---|
| Passos | `READ_STEPS` | total do dia (`DailyHealthValues`) |
| Distância | `READ_DISTANCE` | total do dia, em metros, e distância de cada atividade |
| Energia ativa | `READ_ACTIVE_CALORIES_BURNED` | total do dia, em kcal, e energia de cada atividade |
| Exercícios | `READ_EXERCISE` | atividades físicas (`ActivitySessions`) |
| Peso | `READ_WEIGHT` | registro de peso (`BodyMeasurements`) |
| Composição corporal | `READ_BODY_FAT` e `READ_LEAN_BODY_MASS` | gordura (%) e massa magra nos registros de corpo |
| Frequência cardíaca | `READ_HEART_RATE` e `READ_RESTING_HEART_RATE` | FC média e de repouso do dia |
| Histórico | `READ_HEALTH_DATA_HISTORY` | permite ler mais de 30 dias antes da primeira permissão (Android 15, ou 14 com a extensão de SDK 13) |

Sem a permissão de histórico, o Health Connect entrega só os dados a partir de 30 dias antes da primeira permissão concedida.
Leituras acontecem só com o app aberto: ler em segundo plano exigiria outra permissão (`READ_HEALTH_DATA_IN_BACKGROUND`), que o
GymTrack não pede.

## Sem dupla contagem

- **Totais diários**: vêm da agregação do próprio Health Connect por dia local, que resolve a sobreposição entre apps (o mesmo
  passo contado pelo relógio e pelo celular entra uma vez). No GymTrack, cada fonte tem a sua linha por dia e métrica, e a
  exibição usa uma só: **digitado › Health Connect › arquivo**. Nunca se somam.
- **Atividades e medições**: entram uma vez por registro da origem (identificador do Health Connect, índice único por perfil,
  fonte e identificador). A distância e a energia de uma atividade vêm só dos registros do **mesmo app** de origem dentro do
  horário dela, proporcionais à sobreposição.
- **Treino do GymTrack**: uma atividade importada no mesmo horário de um treino concluído é só sinalizada ("o mesmo esforço visto
  por dois apps"); o volume e as séries do treino não mudam.
- **Balanço energético** (fase 4): a energia ativa do dia importada é usada sozinha no gasto estimado, porque já inclui as
  caminhadas e os treinos que o aparelho mediu. Sem ela, o GymTrack estima minuto a minuto: o treino do GymTrack e a mesma
  atividade vinda do relógio contam uma vez, e os passos dados durante uma atividade já contada saem da conta. O GymTrack não
  lê "calorias totais" (`TotalCaloriesBurnedRecord`): o metabolismo basal é estimado pelo próprio app e nunca entra duas vezes.

## O que acontece quando algo muda

| Situação | Resultado |
|---|---|
| Registro alterado ou apagado na origem, nos últimos 30 dias | A próxima atualização muda ou remove aqui |
| Registro apagado na origem, há mais de 30 dias | Continua no GymTrack (o histórico só acrescenta); use "Apagar dados importados" e importe de novo |
| Permissão retirada de uma categoria | A categoria deixa de ser lida; o que já entrou fica, com aviso no registro |
| Leitura que falha (ou limite de leituras do Health Connect) | Nada é apagado; o que foi lido fica; a próxima atualização tenta de novo |
| Outro perfil aberto no meio da leitura | A sincronização termina gravando no perfil em que começou |
| Ligar em um segundo perfil do mesmo aparelho | Recusado com o nome do perfil já ligado (os dados de saúde do aparelho são de uma pessoa) |
| Backup restaurado em outro aparelho ou depois de reinstalar | A ligação fica inativa até ser refeita; os dados importados ficam |
| Exclusão do perfil | Tudo o que o perfil importou sai com ele |

Registros vindos do Health Connect não podem ser editados nem excluídos um a um no GymTrack: corrigir uma cópia esconderia a
divergência, e apagá-la faria o registro voltar na próxima atualização. Para corrigir, use o app de origem.

## Arquivo CSV

Uma linha por dia, separador `;` ou `,` (com `,` os decimais usam ponto), colunas **Data** (dd/mm/aaaa ou aaaa-mm-dd), **Passos**,
**Distância (km)**, **Energia ativa (kcal)**, **FC de repouso (bpm)** e **FC média (bpm)**; colunas ausentes são ignoradas e os
cabeçalhos em inglês também são aceitos. Passos com separador de milhar ("9.500") valem 9500. Importar de novo um dia substitui o
valor que veio de arquivo, sem somar. O CSV exportado pelo GymTrack (`gymtrack-atividade-….csv`) tem as mesmas colunas e serve de
modelo. Limites: 5 MB e 20 mil linhas por arquivo; linhas inválidas são ignoradas e listadas com o número da linha.

## Exigências para publicar na Google Play

O app ainda não foi publicado. Para um app que lê o Health Connect, a Play Console pede (veja
[publicacao-google-play.md](publicacao-google-play.md)):

- **Declaração de apps de saúde** (Conteúdo do app), com a justificativa de cada tipo de dado lido; refazer quando os tipos mudarem.
- **Política de privacidade pública** (URL ativa, não PDF), na página da loja e no app, igual à exibida pelo Health Connect.
  O texto já existe no app (`HealthPrivacyText`, mostrado em Integrações e pela `HealthPrivacyActivity`), mas **publicar uma página
  na internet depende de autorização do dono do projeto** (decisão D16).
- **Segurança dos dados**: o formulário é obrigatório mesmo sem coleta; dados processados só no aparelho não contam como coletados.
- Descrição da loja com o aviso de que o app não é um dispositivo médico.

## HealthKit (pendente)

A integração com o app Saúde do iPhone **não foi implementada**: não há Mac neste ambiente para compilar o projeto iOS nem iPhone
para testar, e uma integração de saúde não é declarada pronta sem compilação e teste reais. O que já está pronto e serve ao
HealthKit: o contrato `IHealthDataProvider`, as regras de sincronização (`HealthSyncService`), as tabelas, o backup e as telas.

Para implementar, num Mac com Xcode compatível com o workload iOS:

1. Ativar a capacidade **HealthKit** no App ID e no perfil de provisionamento; `Entitlements.plist` com
   `com.apple.developer.healthkit`; `NSHealthShareUsageDescription` no `Info.plist` (só leitura).
2. Criar `Platforms/iOS/HealthKitProvider.cs` com `HKHealthStore`: totais diários com `HKStatisticsCollectionQuery` (passos,
   distância, energia ativa; FC média e de repouso), atividades com `HKWorkout`, peso, gordura e massa magra com amostras.
   Registrá-lo em `MauiProgram.cs` no lugar do `UnavailableHealthDataProvider`.
3. **Cuidado com a privacidade de leitura do HealthKit**: o sistema não informa se a leitura foi negada (uma consulta sem permissão
   só volta vazia). O espelho dos 30 dias, que apaga o que sumiu da origem, não pode tratar uma leitura vazia como "apagado na
   origem"; o provedor precisa distinguir isso (por exemplo, não espelhar remoções de categorias sem amostras) antes de ligar o
   espelho.
4. O HealthKit não tem a permissão de histórico do Health Connect: `SupportsHistoryAccess` e `HasHistoryAccessAsync` devolvem
   verdadeiro.
5. Testar no iPhone: ligar, negar e conceder categorias, histórico, apagar na origem, troca de perfil no meio da leitura, backup.
6. Conferir o `PrivacyInfo.xcprivacy` (os dados ficam no aparelho; nada é coletado).

## Samsung Health

O Samsung Health SDK for Android foi descontinuado (31/07/2025) e não é usado. Os dados do Samsung Health e do Galaxy Watch chegam
pelo Health Connect quando o próprio Samsung Health está configurado para compartilhar com ele; o nome do app de origem aparece no
registro. O `DataSource.SamsungHealth` está reservado e não é gravado hoje. O Samsung Health Data SDK só seria avaliado se houvesse
um dado necessário que o Health Connect não entrega, seguindo as condições de acesso publicadas pela Samsung.

## Android 10 a 13

A API do sistema (`android.health.connect`) existe a partir do Android 14. Nas versões anteriores o Health Connect é um app à
parte, acessado pela biblioteca Jetpack `androidx.health.connect:connect-client`; o pacote .NET dessa biblioteca não pôde ser
instalado junto com as dependências do MAUI (conflito de versões, NU1107). Nesses aparelhos a tela de integrações diz que a
leitura não está disponível e oferece o CSV. Se um pacote compatível for publicado, um segundo provedor pode atender essas versões
sem mudar regras nem telas.

## Limitações conhecidas

- Não executado num aparelho real (sem emulador com aceleração neste ambiente): o pedido de permissões, a tela de privacidade
  aberta pelo Health Connect e a leitura de dados reais precisam ser conferidos num Android 14+.
- Remoções na origem só são espelhadas nos últimos 30 dias (veja a tabela acima).
- Sem leitura em segundo plano: os dados novos entram quando o app é aberto.
- No computador, a tela de integrações conta e apaga só os dados do Health Connect (o HealthKit não existe ainda).
