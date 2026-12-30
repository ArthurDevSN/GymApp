# Sincronização entre aparelhos (opcional, em construção)

A sincronização vai permitir usar o mesmo perfil em mais de um celular. Ela é **opcional e fica desligada por padrão**: o
GymTrack continua funcionando por inteiro sem internet e sem conta. Os dados saem do celular **cifrados de ponta a ponta**.
O servidor guarda apenas bytes que não consegue ler; o próprio aparelho é a cópia principal.

**Situação atual: as etapas S1, S2 e S3 foram entregues, mas nenhum servidor foi publicado (S4).** Por isso, o app de
hoje ainda não sincroniza com ninguém: a sincronização só aparece num build feito com o endereço de um servidor
(`-p:GymTrackSyncServer=https://…`, seção 12). Sem esse endereço, o app não tem a tela de sincronização nem a permissão
`INTERNET` no Release, e continua 100% offline.

A S4 está preparada para o plano grátis do Render, com o banco no Neon (seção 14). A imagem do servidor foi construída e
testada num contêiner, mas criar as contas e publicar dependem do dono do projeto.

A S1 contém:
- as regras de sincronização;
- a conversão dos dados em documentos e de volta;
- a chave da conta e a cifra;
- a aplicação, no SQLite, dos documentos recebidos.

A S2 contém o servidor (seção 11). Ele é uma API sem interface, com a página de exclusão de conta, e foi testado só contra
um PostgreSQL local, também dentro da imagem do Render. **Ainda não foi publicado**: isso é a S4 e depende do dono do
projeto.

A S3 contém a parte do app (seção 12):
- a migração `AddSync`, com o estado da sincronização de cada perfil;
- o motor, que detecta, recebe, aplica e envia;
- o cliente HTTP do contrato da S2 e a guarda da chave no armazenamento seguro do sistema;
- a tela de sincronização, os gatilhos, a permissão `INTERNET` (só no build com servidor) e os textos de privacidade.

**Onde fica o código:**
- regras puras: `Domain/Sync/SyncDocuments.cs` (tipos e nomes), `Domain/Sync/SyncClock.cs` (relógio) e
  `Domain/Sync/SyncRules.cs` (escopo e junção);
- chave e cifra: `Application/Sync/AccountKey.cs`, `Application/Sync/SyncKeys.cs` e `Application/Sync/SyncEnvelope.cs`;
- modelos: `Application/Sync/SyncModels.cs`, com o contrato `ISyncDocumentStore` em `Application/Abstractions`;
- textos: `Application/Text/SyncText.cs`;
- leitura e aplicação: `Infrastructure/Sync/SyncDocs.cs` (formato), `Infrastructure/Sync/SyncDocumentStore.cs` (leitura) e
  `Infrastructure/Sync/SyncDocumentStore.Apply.cs` (aplicação);
- contrato da API, usado pelo app e pelo servidor: `Application/Sync/SyncApi.cs`;
- servidor: `src/GymTrack.Server`, com a página de exclusão em `wwwroot/excluir-conta`;
- publicação do servidor (seção 14): a imagem em `src/GymTrack.Server/Dockerfile`, com o `.dockerignore` da raiz, e o
  Blueprint do Render em `render.yaml`, também na raiz;
- motor e serviço do app: `Domain/Sync/SyncEngineRules.cs`, `Application/Sync/SyncEngine.cs`, `Application/Sync/SyncService.cs`
  e `Application/Sync/SyncClient.cs`; o cliente HTTP em `Infrastructure/Sync/SyncApiClient.cs`; a tela e os gatilhos em
  `Mobile/Views/SyncPage.xaml`, `Mobile/ViewModels/SyncViewModels.cs` e `Mobile/Services/SyncServices.cs`.

**Testes:**
- `tests/GymTrack.UnitTests/SyncTests.cs` e `tests/GymTrack.IntegrationTests/SyncDocumentTests.cs`. Os testes de
  integração usam dois apps de teste, cada um com o seu banco, como se fossem dois aparelhos da mesma conta.
- `tests/GymTrack.Server.Tests`, para o servidor (seção 11).
- `tests/GymTrack.UnitTests/SyncEngineRulesTests.cs` e `tests/GymTrack.IntegrationTests/SyncEngineTests.cs`, para o motor
  com um servidor em memória que segue as regras do real. `tests/GymTrack.IntegrationTests/SyncServerTests.cs` liga dois
  aparelhos de teste ao servidor real, sobre um PostgreSQL de teste (precisa de `GYMTRACK_TEST_PG`, como os testes do
  servidor), e confere o cliente HTTP com respostas fabricadas.

## 1. Decisões aprovadas

| Decisão | O que ficou decidido |
|---|---|
| D17 | A regra "offline-first" passa a ser "offline-first com sincronização opcional, desligada por padrão". O servidor é permitido. |
| D18 | Conta só com uma chave, sem e-mail, senha ou login de terceiros, e criptografia de ponta a ponta. |
| D19 | O que sincroniza na primeira versão: a tabela da seção 3. |
| D20 | Hospedagem inicial da API no Azure App Service F1, região Brazil South. O banco do servidor fica no Neon, em São Paulo. **Revista em 29/12/2026:** o dono do projeto não tem conta na Azure e pediu para preparar o plano grátis do Render, que não pede cartão. A API fica na região Virginia, nos EUA, com uma instância só. O banco continua no Neon, e a região dele é escolhida ao criar o projeto (seção 14). O Azure F1 fica como alternativa. |
| D21 | Fotos e dados do Health Connect ficam para depois. |
| D22 | Cota de 25 MB por conta e limite de contas novas por IP. |

## 2. Etapas

| Etapa | Entrega | Situação |
|---|---|---|
| S0 | Decisões aprovadas; CLAUDE.md e documentação atualizados | Entregue com a S1. Os textos de privacidade mudaram na S3. |
| S1 | Regras, conversão dos dados, chave e cifra, ainda sem rede, com testes | **Entregue** |
| S2 | Servidor `src/GymTrack.Server` (ASP.NET Core, EF Core com Npgsql), testado contra um Postgres local | **Entregue**, sem publicação |
| S3 | Parte do app: migração `AddSync`, motor de sincronização, tela, permissão `INTERNET` e textos de privacidade | **Entregue**. Só liga num build com o endereço do servidor. |
| S4 | Neon e Render, publicação da API, página de exclusão de conta e política de privacidade | **Preparada** (imagem, `render.yaml` e guia da seção 14). Publicar depende do dono do projeto. |
| S5 | Build Release, Play Console e teste fechado no celular | Depende do dono do projeto |

## 3. O que sincroniza

| Sincroniza | Fica só no aparelho |
|---|---|
| Perfil: nome, nascimento, sexo, altura, objetivo, experiência | PIN, código de recuperação, foto do perfil |
| Preferências do perfil: unidade, descanso, RPE/RIR, incremento, início da semana, metas, barra e anilhas, aquecimento, layout do Início | Tema, som, vibração, notificações, resposta tátil, tela ligada |
| Programas, fichas, versões das fichas e ciclos | Lembretes (cada aparelho pede a própria permissão) |
| Treinos **concluídos**, com exercícios, séries e o snapshot | Treino em andamento (sobe quando termina) |
| Exercícios e alimentos personalizados; favoritos, notas, descanso padrão e arquivamento | A biblioteca (cada aparelho já tem a sua) e a imagem escolhida para um exercício |
| Peso, composição, medidas e atividade **digitados ou importados de arquivo** | Dados de plataformas de saúde (Health Connect, HealthKit, Samsung Health): cada aparelho importa os seus |
| Diário alimentar, refeições favoritas e água | Fotos de evolução e imagens importadas (para depois, D21) |
| — | Recordes (recalculados em cada aparelho), dados de exemplo e o perfil de exemplo |

As regras ficam em `SyncScope`. Um perfil de exemplo não é lido nem recebe documentos: `ISyncDocumentStore` recusa os dois
casos.

## 4. Documentos

Os dados de um perfil viram **documentos**. Um documento é um registro ou um agregado, como o treino com os exercícios e as
séries, ou a versão da ficha com os exercícios planejados. Os documentos são o que é cifrado, enviado e comparado.

### Tipos, em ordem de aplicação

`profile`, `settings`, `exercise`, `food`, `exercise-state`, `food-state`, `program`, `template`, `template-version`,
`cycle`, `session`, `food-entry`, `favorite-meal`, `water`, `body-measurement`, `circumference`, `daily-value`, `activity`.

Cada documento só referencia tipos que vêm antes dele na lista. A chave de texto de cada tipo (`SyncDocKinds`) nunca muda, e
o número do enum não é gravado em lugar nenhum.

### Nomes

O nome é `tipo:chave` (`SyncDocName`). A chave tem uma destas formas:

| Forma da chave | Exemplo | Usada em |
|---|---|---|
| Sem chave | `profile`, `settings` | Um documento por perfil |
| Id do registro (GUID, formato "D") | `session:0193e5a1-…` | Tudo o que é criado no app. O id é o mesmo em todos os aparelhos. |
| Referência ao item | `exercise-state:lib:supino-reto-barra`, `food-state:own:0193…` | Camada pessoal de um exercício ou alimento |
| Origem + id externo | `body-measurement:ext:2:balanca:2026-12-01T07:00` | Registros importados de arquivo |
| Dia + local | `circumference:day:2026-12-05:1` | Medida digitada: uma por local e por dia |
| Dia + métrica + origem | `daily-value:2026-12-05:1:1` | Total diário: um por dia, métrica e origem |

As chaves naturais seguem os índices únicos do banco. Assim, a mesma medida digitada ou a mesma importação feita nos dois
aparelhos vira um documento só, e não dois registros.

### Referências a exercícios e alimentos

Cada instalação tem ids diferentes para a biblioteca. Por isso os documentos referenciam o exercício ou alimento assim:
- da biblioteca, pela chave estável: `lib:supino-reto-barra`;
- personalizado, pelo id: `own:0193…`.

Ao aplicar, o app troca a chave da biblioteca pelo id local. Na leitura, uma referência que não sincroniza é tratada assim:
- **opcional** (por exemplo, o programa de um treino de exemplo): vira nula no documento;
- **obrigatória** (por exemplo, o exercício de uma série): o documento não é gerado.

### Conteúdo

O conteúdo é JSON canônico, gerado com System.Text.Json por geração de código (`SyncJsonContext`), sem reflexão. O texto
é o mesmo em qualquer aparelho e em qualquer idioma:
- nomes dos campos em camelCase;
- campo vazio não é escrito;
- datas e horas em UTC no formato `2026-12-05T10:00:00.0000000Z`;
- dias no formato `2026-12-05`;
- decimais com ponto e sem zeros à direita (`82.5`);
- filhos (exercícios, séries, fases, itens) ordenados pela posição e, no empate, pelo id.

Os campos do aparelho não entram no documento. São eles: PIN, foto, preferências do aparelho, `PreferredMediaId`,
`IsSample`, `LastUsedAt`, ids locais do perfil e `ProfileId`.

O **hash** do documento é o SHA-256 dos bytes do JSON, em hexadecimal minúsculo (`SyncDocument.Hash`). Dois aparelhos com
os mesmos dados geram os mesmos nomes e os mesmos hashes. É isso que permite saber o que mudou sem guardar um histórico de
alterações.

Campo novo numa entidade que sincroniza precisa entrar em quatro lugares: no documento (`SyncDocs.cs`), na leitura, na
aplicação e nos testes. Um campo que o app não conhece é tratado como dado de uma versão mais nova (seção 7).

## 5. Chave da conta e chaves derivadas

A **chave da conta** (`AccountKey`) é formada por 128 bits aleatórios, gerados no aparelho:
- aparece para a pessoa como 28 caracteres em grupos de 4, por exemplo `000G-40R4-0M30-E209-185G-R38E-1XNZ`;
- usa o Base32 de Crockford, que não tem I, L, O e U;
- os 28 caracteres levam os 128 bits da chave e mais 12 bits de verificação, que pegam erros de digitação;
- a leitura ignora espaços e traços (inclusive os traços longos), aceita minúsculas e troca O por 0 e I ou L por 1;
- os erros têm mensagens próprias em `SyncText.KeyError`.

A chave fica no armazenamento seguro do sistema (S3), nunca no banco, no backup ou em registros.

Da chave saem quatro valores, por HKDF-SHA256 (RFC 5869) com o sal `GymTrack.Sync.v1` (`SyncKeys`):

| Rótulo | Tamanho | Uso |
|---|---|---|
| `account-id` | 16 bytes, em hexadecimal | Identifica a conta no servidor |
| `auth` | 32 bytes, em Base64url | Segredo de acesso. O servidor guarda só o hash dele. |
| `data-key` | 32 bytes | Chave AES-256-GCM dos documentos. Nunca sai do aparelho. |
| `doc-id` | 32 bytes | Chave HMAC dos identificadores dos documentos. Nunca sai do aparelho. |

O identificador de um documento no servidor é `HMAC-SHA256(doc-id, "doc\n" + nome)`, cortado em 16 bytes e escrito em
Base64url (22 caracteres). O mesmo nome dá o mesmo identificador em todos os aparelhos da conta. Sem a chave, o servidor não
descobre o nome nem consegue testar nomes prováveis, como datas e tipos.

Os testes de unidade conferem o vetor do RFC 5869 e valores fixos calculados de forma independente.

## 6. Envelope cifrado

Cada documento sai num envelope (`SyncEnvelope`).

**O conteúdo, antes da cifra:**

| Parte | Tamanho |
|---|---|
| Versão | 1 byte |
| Marcas (bit 0 = exclusão) | 1 byte |
| Nome | 2 bytes de tamanho + nome em UTF-8 |
| Carimbo | 1 byte de tamanho + carimbo em ASCII |
| Dados | O resto. Exclusão não tem dados. |

Esse conteúdo é comprimido com Deflate e cifrado com AES-256-GCM, com nonce aleatório de 12 bytes e etiqueta de 16 bytes.

**O envelope que sai:**

| Parte | Tamanho |
|---|---|
| Versão do formato | 1 byte |
| Nonce | 12 bytes |
| Conteúdo cifrado | Variável |
| Etiqueta | 16 bytes |

**Dados autenticados:** `GymTrack.Sync.v1\n` + identificador da conta + `\n` + identificador do documento + `\n` + byte da
versão. Por isso o servidor não consegue trocar documentos de lugar ou de conta, nem rebaixar a versão do formato, sem que
a abertura falhe.

A abertura também confere se o nome de dentro gera o mesmo identificador. Um envelope recusado nunca é aplicado. Os casos
são:
- corrompido ou de outra conta;
- fora do lugar;
- formato desconhecido;
- grande demais.

O AES-GCM do .NET existe no Android e, desde o .NET 9, no iOS. Não há alternativa com outra cifra: se
`SyncEnvelope.IsSupported` for falso, a sincronização fica indisponível nesse aparelho. Isso ainda precisa ser conferido num
celular real (S5).

## 7. Aplicação dos documentos recebidos

`ISyncDocumentStore.ApplyAsync` grava os documentos que já venceram a comparação de carimbos. Quem decide é o motor
(seção 12), pelo relógio da seção 8.

**Como os documentos são aplicados:**
- A gravação usa sempre o contexto do perfil. O filtro global e a falha fechada do `GymTrackDbContext` valem como em
  qualquer serviço, e não existe nenhum `IgnoreQueryFilters()` novo. As verificações de referência entre perfis são as que
  os repositórios já fazem (`IsReferencedAsync`).
- A ordem é: inclusões e alterações na ordem dos tipos; depois, exclusões na ordem inversa. Dentro de um tipo, os
  documentos seguem a ordem do nome.
- Tudo acontece numa transação, com um ponto de salvamento por documento. Cada documento entra inteiro ou não entra, e um
  documento ruim não impede os outros. Um erro inesperado ou o cancelamento desfaz o lote inteiro.
- Os recordes dos exercícios afetados por treinos recebidos ou excluídos são recalculados na mesma transação. As
  preferências em memória são descartadas quando mudam.
- Aplicar duas vezes os mesmos documentos não muda nada.

**Resultado** (`SyncApplyReport`):

| Lista | Significado |
|---|---|
| `Applied` | Aplicados, inclusive os que já estavam iguais |
| `KeptInUse` | Exclusões que viraram arquivamento ou manutenção, porque o item é usado aqui. O item volta a subir (seção 12). |
| `Deferred` | Ficam para depois: `MissingReference` (referência que ainda não chegou), `UnknownLibraryItem` (biblioteca mais antiga) e `UnsupportedDocument` (tipo, campo ou valor de uma versão mais nova do app) |
| `Rejected` | Recusados: `InvalidData` (ilegível, fora das faixas ou nome repetido no lote), `IdConflict` (o id já pertence a outro perfil deste aparelho, à biblioteca, a um dado de exemplo ou a um treino em andamento) e `DatabaseRefused` |

`ProfileChanged` e `SettingsChanged` avisam o que precisa ser recarregado. As mensagens ficam em `SyncText.Issue`.

Uma referência que ainda não chegou **nunca vira nula**. Se virasse, o aparelho publicaria o documento sem o vínculo e o
estragaria nos outros aparelhos.

### Regras por tipo

Cada tipo segue a mesma regra que o app usa:

| Tipo | Inclusão ou alteração | Exclusão |
|---|---|---|
| Perfil e preferências | Só os campos sincronizados. Nada do aparelho é sobrescrito. | Nunca exclui: o item é mantido e volta a subir |
| Exercício personalizado | Músculos secundários atualizados um a um. O exercício novo ganha a imagem provisória do grupo, que acompanha a troca de grupo. | Exclui se nunca foi usado; senão, arquiva para o perfil |
| Alimento personalizado | Valores conferidos nas faixas do app | Exclui se nunca foi usado; senão, arquiva para o perfil |
| Camada pessoal (exercício) | Favorito, notas, descanso e arquivamento | Volta aos padrões. A linha só sai se não guardar a imagem escolhida neste aparelho. |
| Camada pessoal (alimento) | Favorito e arquivamento | A linha sai |
| Programa | Os campos do programa e a situação | Exclusão definitiva, como no app: fichas e versões saem; treinos e fases de ciclo perdem só o vínculo |
| Ficha | Os campos da ficha | Exclui se nunca foi usada; senão, arquiva. Se o programa sai no mesmo lote, a ficha sai com ele. |
| Versão da ficha | Os exercícios planejados. Os grupos chegam normalizados (invariante 11), como o app grava; senão, o documento é recusado. | Uma versão usada aqui fica, e a ficha fica com pelo menos uma versão. Se a ficha ou o programa saem no mesmo lote, a versão sai com eles. |
| Ciclo | De 1 a 12 fases, até 104 semanas | Exclui |
| Treino | Chega sempre concluído, com o snapshot inteiro e os grupos normalizados. Não substitui um treino em andamento aqui (conflito). | Exclui e recalcula os recordes. Um treino em andamento aqui fica. |
| Diário, refeição favorita, água | Os valores copiados do alimento no registro (invariante 1) | Exclui |
| Peso, medidas, total diário, atividade | Só origem digitada ou arquivo. Um registro de plataforma de saúde é recusado. | Exclui, sem tocar em dado de exemplo |

O caminho da imagem no snapshot do treino é guardado como veio. Se o arquivo não existe neste aparelho, a tela mostra a
imagem provisória.

### Dois programas ativos

O perfil tem no máximo um programa ativo. Se cada aparelho ativou um programa offline, fica ativo o atualizado por último
(`ActiveProgramRule`). No empate, fica o de maior id. Um programa de exemplo local sempre perde.

O programa que perde fica inativo **sem mudar a data de atualização**. Assim, os dois aparelhos geram o mesmo documento e
param de trocar o programa entre si. Nenhum programa é ativado sozinho.

### Versões da ficha com o mesmo número

Cada aparelho pode criar offline a "versão 2" da mesma ficha. As duas versões sobrevivem (`TemplateVersionNumbering`):
- fica com o número a versão criada antes; no empate, a de menor id;
- a outra passa para o número seguinte ao maior da ficha.

A regra é a mesma nos dois aparelhos, que chegam à mesma numeração. O snapshot dos treinos não muda.

### Chave natural

Medida digitada (dia e local), total diário (dia, métrica e origem) e registro importado (origem e id externo) encontram a
linha local pela chave, não pelo id. Uma linha local criada antes da sincronização tem outro id e é atualizada no lugar.

Itens criados separadamente nos dois aparelhos, como dois exercícios "Supino articulado" ou dois registros de água,
continuam separados. Não há junção por nome.

## 8. Relógio e conflitos

Cada alteração recebe um carimbo de **relógio lógico híbrido** (`HybridLogicalClock`, Kulkarni et al., 2014). O carimbo
junta os milissegundos do relógio, um contador e o identificador aleatório do aparelho. Em texto, fica assim:
`0193b3c5d6e7-0000-a1b2c3d4e5f60718`.

O relógio:
- nunca anda para trás, mesmo que o relógio do celular volte;
- ao ver um carimbo de outro aparelho, passa a ficar à frente dele.

Num conflito, vence o maior carimbo (`SyncConflict.RemoteWins`), e isso vale também para as exclusões. Dois aparelhos
nunca geram o mesmo carimbo.

**O que o carimbo marca.** O carimbo é dado quando o aparelho *percebe* a alteração, não no instante exato da edição. A
detecção roda ao sair do app (sem rede) e no começo de cada sincronização. Por isso, ele fica perto da hora em que a pessoa
saiu do app depois de editar.

**Quando há conflito.** Só há conflito quando um documento recebido encontra uma alteração deste aparelho ainda não enviada
(`SyncExchangeRules.RemoteWins`). Sem alteração pendente, o recebido sempre vale.

Até a primeira leitura completa da conta, quem vale é o lado que a pessoa escolheu ao entrar nela (seção 12). Depois dela,
vale o maior carimbo. Um carimbo igual ao da alteração local só aparece quando o próprio envio volta na leitura (por
exemplo, quando a resposta do envio se perdeu). Nesse caso, a alteração local fica.

## 9. Limites

| Limite | Valor |
|---|---|
| Dados de um documento, sem compressão | 4 MB |
| Envelope cifrado | 1 MB |
| Nome do documento | 1.024 bytes |
| Cota por conta (D22, no servidor) | 25 MB |

Medido no perfil de exemplo: um treino completo tem cerca de 9 KB de JSON, ou 1,4 KB comprimido. Um registro pequeno, como
água, peso ou medida, tem cerca de 160 B.

Os limites do servidor (lotes, páginas, aparelhos e requisições) estão na seção 11.

## 10. Decisões da S3 (implementadas)

- **Detecção de mudanças.** O app compara os hashes de uma leitura completa com os da última sincronização, e isso é a
  fonte da verdade. Uma marcação no `SaveChanges` pode servir de atalho, mas não basta sozinha: há exclusões em massa
  (`ExecuteDelete`) que não passam por ele.
- **Versões já sincronizadas.** Uma versão de ficha que já subiu conta como **usada** para o `TemplateVersioningPolicy`.
  Mudar a estrutura dela cria uma versão nova (invariante 2) em vez de editá-la no lugar.
- **Novas tentativas.** Documentos em `Deferred` são tentados de novo a cada sincronização. Os em `Rejected` são tentados
  de novo quando a versão do app muda.
- **Exclusões mantidas.** Um item em `KeptInUse` é publicado de novo. Assim, o aparelho que o excluiu recebe o item
  arquivado, e os dois ficam iguais (coberto nos testes de integração).
- **Depois de aplicar.** Se houve mudança, o app chama `ReminderScheduler.RequestRefresh()`. Restaurar um backup desliga a
  sincronização de todos os perfis do aparelho. Ao religar, o app pergunta qual lado vale: "A da conta" ou "A deste
  aparelho" (seção 12).
- **Tabelas novas.** A migração `AddSync` cria o vínculo do perfil com a conta, o estado de cada documento e as pendências.
  Essas tabelas são estado do aparelho e ficam **fora do backup**, numa exceção documentada à invariante 7.
- **Rede e permissões.** A permissão `INTERNET` entra só no build com o endereço do servidor (`GymTrackSyncServer`). A
  chave da conta e os tokens ficam no `SecureStorage` do sistema.
- **Quando sincroniza.** Ao abrir o app (no máximo a cada 30 minutos), ao terminar um treino e pelo botão "Sincronizar
  agora". Nada roda com o app fechado.
- **Respostas do servidor (contrato da S2, seção 11).**
  - Se a época (`epoch`) mudar, a conta foi excluída e criada de novo. O app esquece o cursor e as versões que conhecia e
    envia de novo tudo o que está no escopo.
  - `conflict`: o app baixa o documento, decide pelo carimbo e envia de novo com a versão atual.
  - `quota`: o app avisa a pessoa e continua enviando as exclusões, que liberam espaço.
  - 401 `unauthorized`: o app entra de novo com a chave. Se a resposta for `invalid_credentials`, a conta não existe mais, e
    o app avisa e desliga a sincronização do perfil.
  - 429, 5xx e falha de rede: o app tenta de novo mais tarde, com espera crescente, e respeita o `Retry-After`. O servidor
    não tenta de novo sozinho.

## 11. Servidor (S2)

O servidor é o projeto `src/GymTrack.Server`: uma API sem interface em ASP.NET Core 10, com EF Core e Npgsql sobre
PostgreSQL. É a exceção aprovada em D17 e D20, e nunca uma versão do app para computador. Ele depende só da
`GymTrack.Application`, de onde vêm o contrato (`SyncApi`) e os limites do envelope. O servidor nunca abre um envelope: ele
guarda e devolve bytes.

### O que o servidor guarda

São três tabelas, criadas pela migração `InitialCreate` do próprio servidor (`Data/Migrations`):

| Tabela | Colunas | O que são |
|---|---|---|
| `accounts` | `id`, `public_id`, `auth_hash`, `last_version`, `bytes_used`, `document_count`, `created_at`, `last_seen_at` | `public_id` é o identificador derivado da chave (seção 5), e `auth_hash` é o SHA-256 do segredo de acesso. O `id` é a época da conta. |
| `devices` | `id`, `account_id`, `token_hash`, `label`, `created_at`, `last_seen_at` | `token_hash` é o SHA-256 do token. `label` é o nome do aparelho, cifrado pelo app, com até 256 bytes. |
| `documents` | `account_id`, `doc_id`, `version`, `payload`, `size`, `updated_at` | Só a última versão de cada documento. `payload` é o envelope cifrado (seção 6). |

- Nada disso é legível sem a chave da conta, que nunca sai dos aparelhos.
- O servidor não guarda IP, e-mail, nome, registro de acessos nem conteúdo legível.
- O último acesso da conta e de cada aparelho é atualizado no máximo uma vez por hora. Ele serve só para excluir contas
  abandonadas.
- Excluir a conta apaga os aparelhos e os documentos em cascata.

### Rotas

Os caminhos, os modelos em JSON e os códigos de erro estão em `SyncApi.cs`. O JSON usa nomes em camelCase, e os bytes vão
em Base64.

| Rota | Acesso | O que faz |
|---|---|---|
| `POST /v1/account` | Identificador e segredo | Cria a conta com o primeiro aparelho e devolve o token dele. Se a conta já existe, responde 409 `account_exists`. |
| `POST /v1/session` | Identificador e segredo | Entra na conta e registra um aparelho novo. No limite de 20 aparelhos, sai o usado há mais tempo. |
| `POST /v1/account/delete` | Identificador e segredo | Exclui a conta com tudo o que ela guarda (204). |
| `GET /v1/account` | Token | Uso, cota, número de documentos e aparelhos, com o atual marcado. |
| `DELETE /v1/devices/{id}` | Token | Desconecta um aparelho da conta, inclusive o próprio (204). |
| `GET /v1/changes?since=&limit=` | Token | Mudanças depois do cursor `since`. |
| `POST /v1/changes` | Token | Envia um lote de documentos. |
| `GET /excluir-conta/` | Livre | Página de exclusão da conta. |
| `GET /health` | Livre | Responde "ok" sem abrir o banco, para a verificação da hospedagem. |

- **Identificador e segredo.** O corpo leva:
  - `accountId`, com 32 caracteres hexadecimais;
  - `authSecret`, com 43 caracteres em Base64url;
  - `deviceLabel`, opcional, ao criar a conta ou entrar.

  Conta inexistente e segredo errado têm a mesma resposta: 401 `invalid_credentials`.
- **Token.** Cada aparelho recebe o seu, com 32 bytes aleatórios, e o envia em `Authorization: Bearer`. Desconectar o
  aparelho ou excluir a conta invalida o token na hora (401 `unauthorized`).
- **Época.** As respostas de entrada, conta, envio e leitura trazem `epoch`, o `id` da conta. Se a conta for excluída e
  criada de novo com a mesma chave, a época muda.
- **Erros.** O corpo é `{"error": "...", "message": "..."}`. O código está em `SyncApiErrors`, e o app decide pelo código. A
  mensagem em português serve para quem lê o registro ou usa a página.

### Envio e leitura

- Cada gravação recebe a versão seguinte da conta, num contador próprio de cada conta. A leitura usa essa versão como cursor.
- **Envio.** Um lote tem até 200 documentos e 4 MB de envelopes, e cada envelope tem de 29 bytes a 1 MB. O lote inteiro é
  conferido antes de gravar qualquer item: um item inválido ou repetido recusa o lote todo, com 400, ou com 413 se o lote
  passar de 4 MB.
- **Versão esperada.** Cada item leva `baseVersion`, a versão que o aparelho conhece (0 para documento novo). O resultado de
  cada item é um destes:
  - `stored`: gravado, com a versão nova;
  - `conflict`: a versão atual é outra, e ela volta no resultado. O app decide o que fazer (seção 10): o servidor nunca
    decide qual edição vence.
  - `quota`: o item passaria da cota de 25 MB (D22) ou do limite de documentos.
- Acima da cota, o servidor ainda aceita os itens que não aumentam o uso, para que a pessoa consiga liberar espaço: uma
  exclusão é um envelope pequeno.
- Os itens de um lote são independentes: uns podem ser gravados e outros voltar como conflito ou cota.
- Cada conta recebe um envio por vez, com uma trava na linha da conta. Por isso as versões novas ficam em ordem de gravação,
  e a leitura nunca pula uma.
- **Leitura.** Uma página tem até 500 documentos ou 4 MB, o que vier antes. A resposta traz `cursor` e `more`: o app pede de
  novo com `since=cursor` enquanto `more` for verdadeiro.
- O servidor só sobrescreve documentos. As exclusões são envelopes marcados (seção 6), e um documento só sai junto com a
  conta.

### Limites

| Limite | Valor padrão | Configuração |
|---|---|---|
| Cota por conta | 25 MB (D22) | `Sync:QuotaBytes` |
| Documentos por conta | 250.000 | `Sync:MaxDocuments` |
| Aparelhos por conta | 20 | `Sync:MaxDevices` |
| Contas novas por IP | 5 a cada 24 horas (D22) | `Sync:NewAccountsPerIpPerDay` |
| Contas novas no total | 200 a cada 24 horas | `Sync:NewAccountsPerDay` |
| Entradas e exclusões com o segredo, por IP | 30 por hora | `Sync:CredentialAttemptsPerIpPerHour` |
| Requisições por conta | 600 por hora | `Sync:RequestsPerAccountPerHour` |
| Requisições por IP, em qualquer rota | 1.200 por hora | `Sync:RequestsPerIpPerHour` |
| Corpo da requisição | 8 KB, ou 6 MB no envio de documentos | Fixo |

- Passar de um limite de requisições dá 429 `rate_limited`, com `Retry-After`.
- Um corpo grande demais dá 413 `payload_too_large`, inclusive quando chega sem `Content-Length`.
- Os limites por IP valem antes da autenticação: um token inventado não chega a consultar o banco sem passar por eles.
- No IPv6, os endereços da mesma rede /64 contam juntos.
- A contagem fica na memória do servidor e zera quando ele reinicia. Com mais de uma instância, cada uma contaria sozinha; o
  plano é uma instância só (D20, `numInstances: 1` no `render.yaml`). No plano grátis do Render, o servidor dorme depois de
  15 minutos sem pedidos, e a contagem também zera quando ele acorda (seção 14). A cota e o limite de documentos ficam no
  banco e não zeram.

### Segurança

- **Só HTTPS.** Um pedido sem HTTPS recebe 403 `https_required`, sem redirecionamento, porque o token já teria passado
  aberto. Só o `/health` responde sem HTTPS. As respostas levam HSTS de 365 dias.
- **Atrás do proxy da hospedagem.** Com `Sync:BehindProxy=true`, o esquema vem de `X-Forwarded-Proto`. O IP tem duas
  formas:
  - sem `Sync:ClientIpHeader`, como no Azure: vem do `X-Forwarded-For`, e só o último salto, o do proxy, conta;
  - com `Sync:ClientIpHeader`, como no Render: vem só desse cabeçalho, e o `X-Forwarded-For` é ignorado. No Render, o
    cabeçalho é o `CF-Connecting-IP`, posto pela Cloudflare que fica na frente. Lá, o último salto do `X-Forwarded-For` é
    o do proxy interno, e o primeiro pode ser inventado por quem chama.

  O cabeçalho precisa ter um endereço completo só, IPv4 ou IPv6. Sem um valor válido, o pedido segue com o endereço da
  conexão, que é o mesmo para todos: esses pedidos dividem os limites por IP, em vez de escapar deles. O servidor registra
  um aviso no máximo uma vez por hora, sem IP nem o valor recebido. O `/health` não avisa, porque a verificação da
  hospedagem não passa pela Cloudflare.

  Se a hospedagem já liga os cabeçalhos encaminhados sozinha (`ASPNETCORE_FORWARDEDHEADERS_ENABLED`), o servidor não
  repete.
- **Cabeçalhos.** Todas as respostas levam:
  - a política de conteúdo `SyncServer.ContentSecurityPolicy`, que só permite arquivos do próprio servidor;
  - `X-Content-Type-Options: nosniff` e `X-Frame-Options: DENY`;
  - `Referrer-Policy: no-referrer` e `Cache-Control: no-store`.

  Não há CORS nem cabeçalho `Server`.
- **Segredos.** O servidor guarda só o hash do segredo de acesso e dos tokens, e compara em tempo constante. Um hash rápido
  basta, porque os dois têm 32 bytes aleatórios. Nenhum segredo fica no repositório ou no app: as conexões chegam por
  variáveis de ambiente, e quem entra na conta é a chave da pessoa.
- **Registros.** Não levam corpo de pedido, token, chave, identificadores, nome de aparelho nem IP. Um erro registra o tipo,
  a mensagem e a pilha, e o Npgsql já omite os valores das linhas nos erros do PostgreSQL. Os testes conferem isso,
  inclusive numa falha do banco.
- **Papel do banco com o mínimo.** A API usa um papel que só lê e grava as três tabelas (`SELECT`, `INSERT`, `UPDATE` e
  `DELETE`). Ele não cria nem altera tabelas, não lê o histórico das migrações e não cria papéis nem bancos. As migrações
  usam outro papel, o dono das tabelas.

### Exclusão da conta

- **No app (S3).** A opção de excluir a conta chama `POST /v1/account/delete`.
- **Na página `/excluir-conta/`**, que o Google Play exige para apps com conta:
  - a pessoa digita a chave, e o navegador calcula o identificador e o segredo com a WebCrypto (`keys.mjs`);
  - só esses dois valores vão para o servidor, e a chave não sai do navegador;
  - a página não carrega nada de fora nem usa cookies;
  - as mensagens de erro são as mesmas do app (`SyncText.KeyError`).
- **Contas abandonadas.** Uma conta sem nenhum acesso por 365 dias é excluída com tudo o que guarda
  (`InactiveAccountPurge`). A limpeza roda 1 minuto depois de o servidor subir e, enquanto ele estiver no ar, a cada 24 horas.
  - O prazo é uma regra de retenção tomada na S2 e precisa entrar na política de privacidade (D16).
  - A página diz "um ano": mudar `Sync:InactiveAccountDays` exige mudar a página e a política.

### Configuração

| Variável | Uso |
|---|---|
| `ConnectionStrings__Sync` | Conexão da API, com o papel mínimo. No Neon, o endereço com `-pooler`. |
| `ConnectionStrings__SyncMigrations` | Conexão direta, com o dono das tabelas, só para o comando `migrate`. No Neon, o endereço sem `-pooler`, porque o pooler não segura a trava das migrações. |
| `Sync__BehindProxy` | `true` atrás do proxy da hospedagem (Azure App Service, Render). |
| `Sync__ClientIpHeader` | Só com `BehindProxy`: o cabeçalho com o IP de quem chama. No Render, `CF-Connecting-IP`. Vazio: o último salto de `X-Forwarded-For`, como no Azure. |
| Outras `Sync__…` | Os limites da tabela acima, além de `RequireHttps`, `InactiveAccountDays` e `PurgeEnabled`. |

- O servidor não sobe sem `ConnectionStrings__Sync`. Também não sobe com `Sync:ClientIpHeader` sem `Sync:BehindProxy`,
  nem com um valor que não seja nome de cabeçalho.
- As conexões do servidor (a da API e a do `migrate`) desligam a cifra GSS do Kerberos (`DatabaseSetup.ForServer`). O Neon
  não a oferece, e a imagem mínima não tem a biblioteca: no padrão do Npgsql, cada partida registraria um erro ao
  procurá-la. Uma conexão que peça `GSS Encryption Mode=Require` continua assim.
- O banco precisa ser PostgreSQL 15 ou mais novo. Antes do 15, qualquer papel podia criar tabelas no esquema `public`.
- Nas conexões com o Neon, use `SSL Mode=VerifyFull`.

**Banco novo ou atualização:**

```bash
dotnet GymTrack.Server.dll migrate --Sync:ApiRole=gymtrack_api
```

- O comando aplica as migrações pendentes. Com `--Sync:ApiRole`, deixa o papel da API só com as permissões acima.
- Pode ser repetido sem problema.
- Ele recusa estes papéis:
  - um que não existe;
  - o próprio dono das tabelas;
  - um com atributos de administrador (superusuário, criar papéis, criar bancos, replicação ou ignorar RLS);
  - um que é membro de outro papel.
- No Neon, crie o papel da API por SQL (`CREATE ROLE gymtrack_api LOGIN PASSWORD '…'`), com uma senha longa e aleatória. Os
  papéis criados pelo console entram no `neon_superuser` e seriam recusados.
- O que depende do Neon (papel, `SSL Mode=VerifyFull` e as duas conexões) ainda precisa ser conferido lá, na S4.

**Rodar e testar no computador:**

```bash
dotnet run --project src/GymTrack.Server -- migrate --Sync:ApiRole=gymtrack_api   # com ConnectionStrings__SyncMigrations
dotnet run --project src/GymTrack.Server --launch-profile http                    # com ConnectionStrings__Sync
GYMTRACK_TEST_PG='Host=localhost;Username=…;Password=…;Database=postgres' dotnet test tests/GymTrack.Server.Tests
node --test tests/GymTrack.Server.Tests/web/keys.test.mjs
```

- O perfil `http` usa `http://localhost:5180` e o ambiente Development, que não exige HTTPS.
- Para os testes, `GYMTRACK_TEST_PG` aponta para um PostgreSQL 15 ou mais novo, com um papel que tenha `CREATEDB` e
  `CREATEROLE`. Cada execução cria um banco e um papel de API com nomes aleatórios e apaga os dois no fim.
- Sem essa variável, os testes que usam o banco são pulados, com o motivo, e os outros rodam.
- Um dos testes sobe o servidor no Kestrel de verdade, para conferir o limite de corpo sem `Content-Length`.
- O teste em Node confere o cálculo da página com os mesmos valores fixos dos testes em C#.
- Para construir e rodar a imagem do Render (`docker build -f src/GymTrack.Server/Dockerfile -t gymtrack-server .`), veja
  a seção 14.

## 12. Sincronização no app (S3)

### Build com servidor

O endereço do servidor entra no build, nunca numa tela:

```bash
dotnet build src/GymTrack.Mobile -f net10.0-android -p:GymTrackSyncServer=https://sync.exemplo.com.br/
```

- A propriedade `GymTrackSyncServer` define `GYMTRACK_SYNC` e grava o endereço nos metadados do assembly. O
  `MauiProgram` lê esse endereço para montar o `SyncOptions`.
- O build só aceita a raiz de um endereço `https://`. Outro valor, como `http://`, um caminho ou uma consulta, é recusado
  com erro.
- Com a propriedade, o Android ganha a permissão `INTERNET` (`Platforms/Android/SyncPermission.cs`). O iOS não pede
  permissão para usar a rede.
- Sem a propriedade, `SyncService.IsAvailable` é falso. Não aparece a linha "Sincronização entre aparelhos" nas
  Configurações, não há `INTERNET` no Release e a privacidade continua dizendo "100% offline".
- No Debug, o Android sempre tem `INTERNET`, que vem do SDK para o depurador. Só o manifesto do Release vale para conferir.

### Estado guardado (migração `AddSync`)

| Tabela | Uma linha por | Guarda |
|---|---|---|
| `SyncLinks` | perfil ligado | Conta (`AccountId`, público), época, aparelho, nó do relógio, último carimbo, cursor da leitura, modo de junção, último problema, espera e uso da conta |
| `SyncDocStates` | documento conhecido | Versão no servidor, carimbo e hash do conteúdo combinado com a conta; carimbo e hash da alteração deste aparelho ainda não enviada |
| `SyncPendingDocuments` | documento recebido e ainda não aplicado | O envelope, **ainda cifrado**, com a versão, o motivo (`Issue`), se foi recusado e a versão do app que o recebeu |

As três tabelas:
- são `IProfileOwned` e saem com o perfil;
- ficam **fora do backup** (exceção à invariante 7). Restaurar um backup apaga as três em todos os perfis e as chaves do
  cofre do aparelho.

Para cada documento, o `Hash` de `SyncDocStates` é o conteúdo que está no servidor na `Version` guardada, e
`PendingClock`/`PendingHash` descrevem a alteração local que ainda não subiu. Um documento pendente de aplicação guarda
também o hash local do momento em que chegou. Assim, uma edição feita aqui depois disso vale mais que ele.

Um perfil liga a uma conta só por vez. Uma chave já usada por outro perfil deste aparelho é recusada (`KeyInUse`):
`SyncStateRepository.FindProfileUsingAccountAsync` lê os vínculos de todos os perfis (`IgnoreQueryFilters()`, exceção
documentada na invariante 6 do CLAUDE.md) só para responder qual perfil usa a conta.

### Chave e token

- A chave da conta e o token de cada vínculo ficam no armazenamento seguro do sistema (`SyncSecrets` sobre `ISecureStore`).
  No Android, é o `SecureStorage` do MAUI, com a chave de cifra no Android Keystore. No iOS, é o Keychain, com
  `AfterFirstUnlockThisDeviceOnly`: a entrada não passa para outro aparelho, nem por backup.
- Nada disso vai para o banco, o backup ou os registros. Uma falha ao ler o cofre registra só o tipo do erro.
- O cofre guarda um índice com o identificador da instalação (`IAppInstallation`, gerado no primeiro uso). Se a instalação
  mudou, as entradas antigas são apagadas. Isso cobre o iOS, onde o Keychain sobrevive à desinstalação do app.
- Sem a chave no cofre, o estado mostra `KeyMissing` ("A chave da conta não está mais neste aparelho…"). A pessoa desliga e
  entra de novo com a chave.
- Copiar a chave marca o conteúdo como sensível na área de transferência do Android, para ele não aparecer na prévia do
  sistema (Android 13 ou mais novo).

### Ligar

- **Primeiro aparelho:** "Criar uma conta". O app gera a chave, cria a conta, mostra a chave com o aviso para guardá-la e
  faz a primeira sincronização. A chave pode ser vista e copiada de novo na tela.
- **Outro aparelho:** "Já tenho uma chave". A chave é normalizada (maiúsculas, traços e espaços; O vira 0, I e L viram 1) e
  conferida pelo dígito de controle antes de qualquer pedido.
- A pessoa escolhe quem vale até a primeira leitura completa da conta:
  - **"A da conta"** (`KeepAccount`, o padrão): vale o que está na conta. Um item excluído na conta também sai daqui, exceto
    se for usado aqui, e então fica arquivado.
  - **"A deste aparelho"** (`KeepDevice`): o que está aqui prevalece.

  Nos dois casos, o que só existe de um lado passa para o outro. Depois da primeira leitura completa, vale o maior carimbo
  (`Merge`).
- O perfil de exemplo não liga a sincronização.
- O nome do aparelho na lista da conta é o fabricante e o modelo (`DeviceInfo`), nunca o nome pessoal do celular. Ele vai
  cifrado com a chave (`SyncDeviceLabel`, até 60 caracteres).

### Uma sincronização

1. **Detecção:** compara os hashes de uma leitura completa com o estado guardado e carimba cada alteração nova
   (`SyncExchangeRules.Detect`). Uma alteração que voltou ao combinado deixa de existir.
2. **Leitura:** lê as mudanças da conta em páginas, abre os envelopes e decide cada documento pelo carimbo. Os que valem são
   aplicados por `ISyncDocumentStore`. O estado é gravado no fim de cada página.
3. **Novas tentativas:** os que esperam outro dado são tentados de novo a cada sincronização. Os que vieram de um app mais
   novo e os recusados são tentados quando a versão do app muda.
4. **Envio:** se algo foi aplicado, detecta de novo, porque o que foi mantido em uso volta a subir. Depois envia as
   alterações com a versão esperada (`baseVersion`). Inclusões e alterações vão na ordem de aplicação; exclusões vão no fim,
   na ordem inversa. Num conflito, lê de novo e decide outra vez, em até três rodadas.

Mais regras:
- Uma operação por vez em cada aparelho. A automática não espera: se outra estiver rodando, ela não acontece. O botão
  espera a vez.
- Cada operação guarda o perfil em que começou. Se a pessoa trocar de perfil no meio, a sincronização termina no perfil em
  que começou, e as telas e preferências do perfil novo não são recarregadas por ela.
- Na conta pode haver um documento de um app mais novo, que este ainda não abre. Ele não é sobrescrito.
- Um envelope que não abre com a chave nunca é aplicado e aparece no resumo.
- Um documento grande demais para sair fica só aqui e também aparece no resumo.

### Quando sincroniza

| Gatilho | Quando |
|---|---|
| Abrir o app, voltar a ele ou entrar num perfil | No máximo a cada 30 minutos, fora da espera depois de falhas |
| Terminar um treino | Na hora, fora da espera depois de falhas |
| "Sincronizar agora" e a primeira sincronização depois de ligar | Sempre |
| Sair do app | Só a detecção, sem rede: carimba as alterações perto da hora da edição |

- Nada roda com o app fechado.
- Depois de falhas seguidas, a espera cresce: 1, 2, 4, 8… minutos, até 6 horas. O `Retry-After` do servidor é respeitado,
  até 24 horas. O botão ignora a espera.
- Se o relógio do celular voltou para antes da última tentativa, a abertura do app também sincroniza.

### Respostas e avisos

| Resposta | O que o app faz |
|---|---|
| Sem rede, conexão caída ou tempo esgotado (90 s) | `Offline`; tenta de novo mais tarde |
| 5xx | `ServerUnavailable`; tenta de novo mais tarde |
| 429 | `RateLimited`; espera o `Retry-After` |
| Sucesso fora do contrato: sem JSON, ou outro código no lugar do 204 (uma página da hospedagem no caminho) | `ServerUnavailable`; tenta de novo mais tarde. Nunca conta como feito: uma exclusão só vale com o 204 do servidor. |
| Outro 4xx, JSON fora do contrato ou JSON no lugar do 204 | `ServerRefused` (versão do app ou do servidor incompatível) |
| 401 `unauthorized` | Entra de novo com a chave, uma vez. O aparelho pode voltar com outro id. |
| 401 `invalid_credentials` | A conta não existe mais: o vínculo vira `AccountGone`, a sincronização para, os dados ficam e a tela oferece desligar |
| Época nova | A conta foi recriada com a mesma chave: o app esquece o cursor e as versões e envia tudo de novo |
| `quota` | Avisa que o espaço acabou; as exclusões continuam saindo, e as alterações novas ficam aqui até haver espaço |

O cliente decide pelo tipo de falha (`SyncApiFailure`), nunca pela mensagem. Um 401 sem o JSON do contrato, como de um proxy
no caminho, conta como token vencido, nunca como conta excluída.

### Aparelhos, desligar e excluir

- **Aparelhos da conta:** a lista mostra o nome de cada aparelho, aberto pela chave, quando entrou, quando apareceu pela
  última vez e o espaço usado.
- **Tirar da lista** não é um bloqueio. Um aparelho que ainda tem a chave volta na próxima sincronização, como um aparelho
  novo. Para tirar um aparelho de vez, exclua a conta e crie outra nos aparelhos que continuam. A tela diz isso.
- **Desligar neste perfil:** o app avisa o servidor, com uma espera curta, e tira este aparelho da lista. Depois apaga a
  chave e o token do cofre e o estado do perfil. Sem rede, o aparelho fica na lista até ser tirado em outro aparelho. A
  conta, os outros aparelhos e os dados daqui continuam.
- **Excluir a conta:** o servidor apaga tudo o que a conta guarda, de todos os aparelhos, e a sincronização desliga aqui.
  Os dados dos celulares ficam. Os outros aparelhos recebem `invalid_credentials` e param. A conta também pode ser
  excluída pela página do servidor, só com a chave (seção 11).

### Perfis e backup

- **Excluir um perfil que sincroniza:** a sincronização dele para, os dados e o estado saem, e o app tira este aparelho da
  conta (se der) e apaga a chave do cofre. A cópia na conta continua: a confirmação avisa que, para apagá-la, é preciso
  excluir a conta antes (`SyncText.DeleteProfileNote`).
- **Restaurar um backup:** o app para a sincronização em andamento e não deixa outra começar até o fim da restauração
  (`SyncService.PauseAsync`). A restauração apaga o estado da sincronização de todos os perfis e as chaves do cofre, e a
  confirmação avisa disso (`SyncText.RestoreNote`). Para voltar, a pessoa entra de novo com a chave e escolhe qual lado
  vale.
- **Só o perfil ativo sincroniza.** Os outros perfis do aparelho ficam parados até a pessoa entrar neles.

### Depois de aplicar

- Os lembretes são refeitos (`ReminderScheduler.RequestRefresh()`).
- As preferências e o perfil em memória são recarregados quando mudam.
- As telas de lista e de resumo que estão abertas se atualizam (`SyncDataChangedMessage`, só nas que optam por isso com
  `ReloadsAfterSync`). Telas de edição não são recarregadas, para não perder o que a pessoa está digitando.

## 13. Limitações conhecidas

- Nenhum servidor foi publicado (S4). O servidor não foi executado no Render nem no Neon. Ele foi testado contra um
  PostgreSQL 16 local, também dentro da imagem do Render e com a CPU limitada como no plano grátis (seção 14). O app só
  sincroniza num build com `GymTrackSyncServer`, e o build padrão continua sem rede.
- O `CF-Connecting-IP` do Render vem de testes públicos de terceiros, não da documentação do Render. Na primeira
  publicação, confira os registros (seção 14).
- No plano grátis do Render, o primeiro pedido depois de 15 minutos parados leva cerca de um minuto. O Render não recomenda
  esse plano para produção.
- A parte do app não foi executada num celular nem num emulador. Ela foi validada pelos testes (o motor com o servidor em
  memória e com o servidor real sobre PostgreSQL), pelo build do Android com XamlC e pelo manifesto gerado no Release.
- O iOS não foi compilado aqui (falta um Mac). Segundo a documentação do .NET MAUI, o `SecureStorage` no simulador do iOS
  precisa do direito de acesso ao Keychain (`Entitlements.plist`). Isso não foi configurado nem testado.
- O `Info.plist` continua com `ITSAppUsesNonExemptEncryption` igual a `false`. Com a cifra de ponta a ponta (AES-GCM do
  sistema), o dono do projeto precisa rever a declaração de criptografia para exportação da Apple antes de publicar no iOS.
- Só o perfil ativo sincroniza. Um perfil em que ninguém entra fica parado.
- A lista de aparelhos não bloqueia ninguém: quem tem a chave entra. Para tirar um aparelho de vez, é preciso excluir a conta
  e criar outra.
- Os limites de requisições ficam na memória e zeram quando o servidor reinicia. No plano grátis do Render, isso acontece a
  cada vez que ele acorda.
- O AES-GCM no Android e no iOS ainda não foi executado num aparelho real. Os testes rodam no Linux.
- Se a pessoa perder a chave da conta e todos os aparelhos, a cópia na nuvem fica ilegível. O que está no celular e no
  backup em arquivo continua intacto.
- Fotos, imagens importadas e dados de plataformas de saúde não sincronizam na primeira versão (D21).

## 14. Publicar no Render (S4)

O repositório tem o que é preciso para publicar o servidor no plano grátis do Render, com o banco no Neon. **Nada foi
criado no Render nem no Neon**: as contas, a publicação e o endereço final dependem do dono do projeto. As regras do Render
e do Neon foram conferidas nas páginas oficiais em 29/12/2026 e podem mudar: confira antes de seguir.

### Arquivos

| Arquivo | O que faz |
|---|---|
| `src/GymTrack.Server/Dockerfile` | Imagem do servidor, construída a partir da raiz. Compila com o SDK do .NET 10 e roda na imagem mínima `aspnet:10.0-noble-chiseled`, sem shell, com o usuário `app` (sem root) e na porta 10000, a padrão do Render. |
| `.dockerignore` (raiz) | Lista do que entra na imagem: só o `global.json`, os dois `Directory.*.props` e os projetos Domain, Application e Server. Ficam de fora `bin`, `obj`, `appsettings.Development.json` (que desliga o HTTPS), `launchSettings.json`, arquivos de chave e `.env`. |
| `render.yaml` (raiz) | Blueprint do Render: o serviço web `gymtrack-sync`, com Docker, plano grátis, região Virginia, verificação em `/health`, uma instância e publicação só manual. A conexão do banco é pedida na criação e nunca fica no arquivo. |

- **ReadyToRun.** O servidor é compilado antes para a CPU da imagem. Com 0,1 de CPU, isso tira uns 6 s do primeiro
  pedido depois de acordar (medidas abaixo).
- **Sem segredos na imagem.** As conexões chegam por variáveis de ambiente. O Render também passa as variáveis do serviço
  como argumentos do build: um `ARG` com o nome de uma delas gravaria o valor nas camadas da imagem. Por isso, o Dockerfile
  não declara nenhum `ARG` desse tipo.
- **Registros.** O ASP.NET registra a DataProtection, que o servidor não usa (não há cookies). Os avisos dela ficam de fora
  dos registros: sem isso, cada partida avisaria que a chave dela some com o contêiner.
- **`migrate`.** A mesma imagem roda o comando: `docker run … gymtrack-server migrate --Sync:ApiRole=…`.

### O que foi conferido aqui

Num contêiner Docker, contra um PostgreSQL 16 local, em 29/12/2026:
- a imagem tem 215 MB e roda com o usuário 1654 (`app`). Ela não leva `appsettings.Development.json`,
  `launchSettings.json` nem arquivos de chave;
- o `migrate` pela imagem aplica as migrações e as permissões do papel da API;
- com as variáveis do `render.yaml`:
  - `/health` responde "ok" sem HTTPS;
  - `/v1/account` responde 403 `https_required` sem `X-Forwarded-Proto` e, com ele, 401 em JSON, com HSTS e os
    cabeçalhos de segurança;
  - a página `/excluir-conta/` abre;
- dois aparelhos de teste, com o motor e o cliente HTTP do app, sincronizaram pela imagem. Os pedidos levaram os cabeçalhos
  esperados da borda do Render, simulados: um `X-Forwarded-For` com vários saltos e o `CF-Connecting-IP`. O limite de
  contas novas seguiu o `CF-Connecting-IP`;
- os registros não tiveram IP nem token. O único aviso foi o esperado, num pedido de teste sem `CF-Connecting-IP`;
- com a CPU limitada a 0,1 e 512 MB de memória, como no plano grátis:

| Imagem | `/health` responde | Primeiro pedido com o banco | CPU até lá | Memória |
|---|---|---|---|---|
| Com ReadyToRun (a do Dockerfile) | 4,8 a 5,1 s | 10,7 a 10,9 s | 1,2 s | 42 MiB; 55 MiB depois da sincronização |
| Sem ReadyToRun (só para comparar) | 4,8 s | 17,0 s | 1,8 s | 50 MiB |

Nesse limite, a sincronização dos dois aparelhos de teste levou 6 s.

Não foi conferido aqui, porque depende do Render e do Neon de verdade:
- quanto o Render leva para acordar. A documentação dele fala em cerca de um minuto, e o Neon também precisa acordar;
- a Cloudflare e o `CF-Connecting-IP`. O Render não documenta esse cabeçalho. Ele aparece em testes públicos de terceiros,
  que também mostram o último salto do `X-Forwarded-For` como um endereço interno do Render;
- o que o Render responde a um app enquanto o servidor acorda. A documentação só fala de uma página de espera para
  navegadores;
- a conexão com `SSL Mode=VerifyFull` no Neon. A imagem tem os certificados raiz do Let's Encrypt e da Amazon.

### Passo a passo

Os passos usam as contas do dono do projeto (Neon, Render e GitHub) e são feitos por ele, ou com a autorização dele.

1. **Neon.** Crie uma conta e um projeto. O plano grátis não pede cartão.
   - **Região.** A recomendada é AWS us-east-1 (N. Virginia), ao lado da API. AWS sa-east-1 (São Paulo) também funciona,
     mas cada consulta fica mais lenta. Ela não evita a transferência internacional, porque a API já fica nos EUA.
   - **Papel da API.** No SQL Editor, crie o papel com uma senha longa e aleatória (por exemplo, `openssl rand -hex 32`):

     ```sql
     CREATE ROLE gymtrack_api LOGIN PASSWORD 'senha-longa-e-aleatória';
     ```

     Crie por SQL, nunca pelo console: os papéis do console entram no `neon_superuser`, e o `migrate` os recusa.
   - **Conexões.** Guarde as duas fora do repositório, no formato do Npgsql e com `SSL Mode=VerifyFull`:
     - a direta (endereço sem `-pooler`), com o dono do banco, só para o `migrate`;
     - a do pooler (endereço com `-pooler`), com o `gymtrack_api`, para a API. Por exemplo:
       `Host=ep-…-pooler.us-east-1.aws.neon.tech;Database=neondb;Username=gymtrack_api;Password=…;SSL Mode=VerifyFull`.

2. **Migrações.** Rode o `migrate` no seu computador, com a conexão direta. Ponha a variável num arquivo fora do
   repositório, para a senha não ficar no histórico do terminal:

   ```bash
   docker build -f src/GymTrack.Server/Dockerfile -t gymtrack-server .
   docker run --rm --env-file ~/gymtrack-neon-migrations.env gymtrack-server migrate --Sync:ApiRole=gymtrack_api
   ```

   O arquivo tem uma linha: `ConnectionStrings__SyncMigrations=Host=ep-….aws.neon.tech;…`. Sem Docker,
   `dotnet run --project src/GymTrack.Server -- migrate --Sync:ApiRole=gymtrack_api` faz o mesmo, com a variável no
   ambiente.

3. **Código no GitHub.** O Render lê o `render.yaml` e o servidor do repositório. Os dois precisam estar no ramo que o
   serviço vai usar.

4. **Render.** Crie uma conta e, no painel, escolha **New › Blueprint**:
   - ligue a conta do GitHub e escolha o repositório e o ramo;
   - o Render mostra o serviço `gymtrack-sync` e pede `ConnectionStrings__Sync`: cole a conexão do pooler com o
     `gymtrack_api`;
   - confirme. A primeira publicação começa sozinha.

   O endereço fica `https://gymtrack-sync.onrender.com` se o nome estiver livre. Se não estiver, use o que o painel
   mostrar, nos passos seguintes também.

5. **Conferir:**

   ```bash
   curl https://gymtrack-sync.onrender.com/health
   ```

   ```bash
   curl -i https://gymtrack-sync.onrender.com/v1/account
   ```

   - O primeiro responde "ok". Se o servidor estava dormindo, pode levar um minuto.
   - O segundo responde 401 com `{"error":"unauthorized",…}`. Um 403 `https_required` quer dizer que o
     `X-Forwarded-Proto` não chegou: confira `Sync__BehindProxy`.
   - Abra `https://gymtrack-sync.onrender.com/excluir-conta/` no navegador.
   - Nos registros do serviço, depois desses pedidos, não pode aparecer "Pedido sem um IP válido no cabeçalho
     CF-Connecting-IP". Se aparecer, o cabeçalho não está chegando, e todos os pedidos dividem os limites por IP.

6. **App.** Faça o build com o endereço na raiz, com a barra no fim (seção 12):

   ```bash
   dotnet publish src/GymTrack.Mobile -f net10.0-android -c Release -p:GymTrackSyncServer=https://gymtrack-sync.onrender.com/
   ```

   O endereço fica dentro do app: trocar de hospedagem depois exige um app novo, e os aparelhos com o app antigo param de
   sincronizar. Se você tiver um domínio próprio e a hospedagem aceitar, use um endereço nele, que pode mudar de lugar
   sem um app novo.

7. **Opcional: cada rede conta sozinha.** Ponha `Sync__NewAccountsPerIpPerDay=1` no painel por um tempo. Crie uma conta
   pelo app em duas redes diferentes, como o Wi-Fi e os dados móveis. As duas passam, e uma segunda conta na mesma rede
   recebe "Muitas tentativas". Depois, exclua as contas de teste pelo app e tire a variável.

**Atualizações.** A publicação é só manual (`autoDeployTrigger: "off"`): um push não muda o servidor. Depois de enviar o
código, use **Manual Deploy › Deploy latest commit** no painel. Se a versão nova tiver uma migração do servidor, rode antes
o `migrate` (passo 2). A migração precisa funcionar também com a versão que ainda está no ar.

### O plano grátis

Segundo a documentação do Render:
- o serviço dorme depois de 15 minutos sem pedidos, e o pedido seguinte o acorda em cerca de um minuto;
- o workspace tem 750 horas de instância por mês, somando todos os serviços grátis. Um serviço sozinho, ligado o mês
  inteiro, cabe;
- o Render pode reiniciar um serviço grátis a qualquer momento e não recomenda esse plano para produção;
- um serviço grátis pode ser suspenso se mandar tráfego demais para fora.

No GymTrack, isso significa:
- **Acordar.** O app espera até 90 s por resposta. A primeira sincronização depois de uma pausa soma o acordar do Render
  e a partida do servidor (até 11 s no primeiro pedido com o banco, medidos aqui). A estimativa é que caiba nos 90 s,
  mas isso não foi medido no Render. Se não couber, a sincronização automática conta como sem conexão e tenta de novo
  depois, com a espera crescente da seção 12. Ao criar a conta ou entrar nela, aparece a mensagem de sem conexão: tentar
  de novo em um minuto resolve. "Sincronizar agora" tenta na hora.
- **Página de espera.** O app pede JSON (`Accept: application/json`), para não ser tratado como navegador. Se o Render
  responder com uma página, o app conta como servidor indisponível e tenta de novo depois (seção 12). Nas rotas sem corpo
  na resposta, como excluir a conta ou tirar um aparelho, só o 204 do servidor conta como feito.
- **Página de exclusão.** Com o servidor dormindo, quem abre a página de exclusão de conta vê antes a página de espera do
  Render, por cerca de um minuto.
- **Limites.** Os limites de requisições zeram a cada vez que o servidor acorda (seção 11). A cota fica no banco.
- **Neon.** O banco grátis também dorme sem uso e acorda no primeiro pedido. O `/health` não abre o banco, para não o
  manter acordado.
- **Onde ficam os dados.** A API fica nos EUA: os envelopes cifrados e os dados que o servidor vê sem cifra (seção 11)
  saem do país. A hospedagem (Render e Cloudflare) pode registrar endereços IP, mesmo que o servidor não os grave.
  A política de privacidade precisa dizer isso (LGPD, art. 33; seção 7 de
  [publicacao-google-play.md](publicacao-google-play.md)).

Para o app público, com mais gente, avalie um plano pago, que não dorme, ou outra hospedagem, como o Azure F1 da decisão
original. O código não depende do Render: a mesma imagem roda em outros serviços de contêiner, e `Sync:BehindProxy` com
`Sync:ClientIpHeader` se ajustam ao proxy de cada um.
