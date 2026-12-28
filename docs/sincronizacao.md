# Sincronização entre aparelhos (opcional, em construção)

A sincronização vai permitir usar o mesmo perfil em mais de um celular. Ela é **opcional e fica desligada por padrão**: o
GymTrack continua funcionando por inteiro sem internet e sem conta. Os dados saem do celular **cifrados de ponta a ponta**.
O servidor guarda apenas bytes que não consegue ler; o próprio aparelho é a cópia principal.

**Situação atual: as etapas S1 e S2 foram entregues, e o app ainda não usa rede.**

A S1 contém:
- as regras de sincronização;
- a conversão dos dados em documentos e de volta;
- a chave da conta e a cifra;
- a aplicação, no SQLite, dos documentos recebidos.

A S2 contém o servidor (seção 11). Ele é uma API sem interface, com a página de exclusão de conta, e foi testado só contra
um PostgreSQL local. **Ainda não foi publicado**: isso é a S4 e depende do dono do projeto.

O app ainda não envia nada, não tem a permissão `INTERNET` nem uma tela de sincronização. Os textos de privacidade continuam
valendo como estão e só mudam na S3, quando a rede entrar.

**Onde fica o código:**
- regras puras: `Domain/Sync/SyncDocuments.cs` (tipos e nomes), `Domain/Sync/SyncClock.cs` (relógio) e
  `Domain/Sync/SyncRules.cs` (escopo e junção);
- chave e cifra: `Application/Sync/AccountKey.cs`, `Application/Sync/SyncKeys.cs` e `Application/Sync/SyncEnvelope.cs`;
- modelos: `Application/Sync/SyncModels.cs`, com o contrato `ISyncDocumentStore` em `Application/Abstractions`;
- textos: `Application/Text/SyncText.cs`;
- leitura e aplicação: `Infrastructure/Sync/SyncDocs.cs` (formato), `Infrastructure/Sync/SyncDocumentStore.cs` (leitura) e
  `Infrastructure/Sync/SyncDocumentStore.Apply.cs` (aplicação);
- contrato da API, usado pelo app e pelo servidor: `Application/Sync/SyncApi.cs`;
- servidor: `src/GymTrack.Server`, com a página de exclusão em `wwwroot/excluir-conta`.

**Testes:**
- `tests/GymTrack.UnitTests/SyncTests.cs` e `tests/GymTrack.IntegrationTests/SyncDocumentTests.cs`. Os testes de
  integração usam dois apps de teste, cada um com o seu banco, como se fossem dois aparelhos da mesma conta.
- `tests/GymTrack.Server.Tests`, para o servidor (seção 11).

## 1. Decisões aprovadas

| Decisão | O que ficou decidido |
|---|---|
| D17 | A regra "offline-first" passa a ser "offline-first com sincronização opcional, desligada por padrão". O servidor é permitido. |
| D18 | Conta só com uma chave, sem e-mail, senha ou login de terceiros, e criptografia de ponta a ponta. |
| D19 | O que sincroniza na primeira versão: a tabela da seção 3. |
| D20 | Hospedagem inicial da API no Azure App Service F1, região Brazil South. O banco do servidor fica no Neon, em São Paulo. |
| D21 | Fotos e dados do Health Connect ficam para depois. |
| D22 | Cota de 25 MB por conta e limite de contas novas por IP. |

## 2. Etapas

| Etapa | Entrega | Situação |
|---|---|---|
| S0 | Decisões aprovadas; CLAUDE.md e documentação atualizados | Entregue com a S1. Os textos de privacidade mudam na S3. |
| S1 | Regras, conversão dos dados, chave e cifra, ainda sem rede, com testes | **Entregue** |
| S2 | Servidor `src/GymTrack.Server` (ASP.NET Core, EF Core com Npgsql), testado contra um Postgres local | **Entregue**, sem publicação |
| S3 | Parte do app: migração `AddSync`, motor de sincronização, tela, permissão `INTERNET` e textos de privacidade | A fazer |
| S4 | Neon e Azure, publicação da API, página de exclusão de conta e política de privacidade | Depende do dono do projeto |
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

`ISyncDocumentStore.ApplyAsync` grava os documentos que já venceram a comparação de carimbos. Na S1, todo documento recebido
vence. Na S3, quem decide é o relógio da seção 8.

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
| `KeptInUse` | Exclusões que viraram arquivamento ou manutenção, porque o item é usado aqui. O item volta a subir (S3). |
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

## 8. Relógio e conflitos (S3)

Cada alteração recebe um carimbo de **relógio lógico híbrido** (`HybridLogicalClock`, Kulkarni et al., 2014). O carimbo
junta os milissegundos do relógio, um contador e o identificador aleatório do aparelho. Em texto, fica assim:
`0193b3c5d6e7-0000-a1b2c3d4e5f60718`.

O relógio:
- nunca anda para trás, mesmo que o relógio do celular volte;
- ao ver um carimbo de outro aparelho, passa a ficar à frente dele.

Num conflito, vence o maior carimbo (`SyncConflict.RemoteWins`), e isso vale também para as exclusões. Dois aparelhos
nunca geram o mesmo carimbo.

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

## 10. Já decidido para a S3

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
  sincronização do perfil; ao religar, o app pergunta se envia os dados do aparelho ou baixa os da conta.
- **Tabelas novas.** A migração `AddSync` cria o vínculo do perfil com a conta, o estado de cada documento e as pendências.
  Essas tabelas são estado do aparelho e ficam **fora do backup**, numa exceção documentada à invariante 7.
- **Rede e permissões.** A permissão `INTERNET` entra só com a sincronização. A chave da conta e os tokens ficam no
  `SecureStorage`.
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
  plano é uma instância só (D20).

### Segurança

- **Só HTTPS.** Um pedido sem HTTPS recebe 403 `https_required`, sem redirecionamento, porque o token já teria passado
  aberto. Só o `/health` responde sem HTTPS. As respostas levam HSTS de 365 dias.
- **Atrás do proxy da hospedagem.** Com `Sync:BehindProxy=true`, o IP e o esquema vêm de `X-Forwarded-For` e
  `X-Forwarded-Proto`, e só o último salto, o do proxy, conta. Se a hospedagem já liga isso sozinha
  (`ASPNETCORE_FORWARDEDHEADERS_ENABLED`), o servidor não repete.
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
| `Sync__BehindProxy` | `true` atrás do proxy da hospedagem (Azure App Service). |
| Outras `Sync__…` | Os limites da tabela acima, além de `RequireHttps`, `InactiveAccountDays` e `PurgeEnabled`. |

- O servidor não sobe sem `ConnectionStrings__Sync`.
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

## 12. Limitações conhecidas

- O app ainda não usa rede nem tem tela de sincronização (S3). Nenhum dado sai do aparelho.
- O servidor não foi publicado nem executado no Neon ou no Azure (S4). Ele foi testado contra um PostgreSQL 16 local.
- Os limites de requisições ficam na memória e zeram quando o servidor reinicia.
- O AES-GCM no Android e no iOS ainda não foi executado num aparelho real. Os testes rodam no Linux.
- Se a pessoa perder a chave da conta e todos os aparelhos, a cópia na nuvem fica ilegível. O que está no celular e no
  backup em arquivo continua intacto.
- Fotos, imagens importadas e dados de plataformas de saúde não sincronizam na primeira versão (D21).
