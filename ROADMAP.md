# Roadmap do GymTrack

## Versão 1.0.0 — entregue

| Etapa | Conteúdo |
|---|---|
| 1 — Fundação | Solução em camadas (Domain, Application, Infrastructure, Mobile), SQLite + EF Core com migração inicial, Shell com 5 abas, design system (escuro/claro, verde neon, Inter, ícones MDI), entidades |
| 2 — Gerenciamento | Biblioteca com 101 exercícios e 14 grupos, exercícios personalizados e favoritos, programas (apenas um ativo), fichas com reordenação, versionamento automático |
| 3 — Execução | Sessões com snapshot, registro série a série, tipos de série, RPE/RIR, sugestão de carga, cronômetro com notificação em primeiro plano, salvamento automático, recuperação após fechamento |
| 4 — Histórico e evolução | Lista e calendário com filtros, detalhes e correção de sessões, comparação entre sessões (inclusive de programas diferentes), recordes recalculáveis, gráficos LiveCharts2, heatmap de frequência e sequências |
| 5 — Qualidade | Backup completo validado e atômico, CSV, testes unitários e de integração, APK Release sem permissão de internet, operações de banco fora da thread de interface |

## Versão 1.1 — suporte a iOS (código pronto, aguardando build em um Mac)

Alvo `net10.0-ios` (iPhone, iOS 15+): notificação local para o fim do descanso, permissão de notificações, exportação para o app
Arquivos, dados fora do backup do iCloud, ajustes visuais nativos, manifesto de privacidade e interpretador Mono para o EF Core.
O código específico do iOS foi compilado contra os assemblies de referência do iOS 26 (APIs do iOS 15+ verificadas), mas o app
ainda não foi gerado nem executado — isso exige um Mac com Xcode.

## Versão 1.2 — tema dourado

Destaque verde neon substituído por dourado, com neutros quentes no modo escuro (padrão) e um modo claro branco revisado
(texto dourado escuro com contraste adequado, vermelho mais escuro para ações destrutivas). Barras do sistema do Android
acompanham o tema, o tema escolhido abre já na primeira tela e ícone e tela de abertura também ficaram dourados.

## Versão 1.3 — versão para computador (Windows, macOS e Linux) — descontinuada

> Removida depois da fase 5 do 2.0: o GymTrack passou a ser só para celular (veja "Só celular" abaixo). O código continua
> no histórico do git.

Novo projeto `GymTrack.Desktop` em Avalonia UI 12 com todas as telas do celular redesenhadas para monitor (menu lateral,
cartões em colunas, atalhos de teclado, diálogos na própria janela, zoom de imagem com a roda do mouse), temas escuro e
claro dourados, aviso sonoro e notificação do fim do descanso, janelas nativas para backup/CSV/imagens e pacotes
autocontidos (`tools/publish-desktop.sh`). Mesmo banco e backup do celular: os dados vão de um para o outro pelo backup.
Conferido com testes de interface sem janela (todas as telas nos dois temas) e executado de verdade no Linux (X11);
os pacotes de Windows e macOS foram gerados e verificados (executável, ícone, assinatura ad hoc), mas não executados
nesses sistemas.

## Versão 1.4 — perfis locais (etapa 1 da evolução: usuários, passos e calorias)

Várias pessoas no mesmo aparelho ou computador, cada uma com os próprios dados, sem login nem internet (decisões D1 a D4,
D10 e D11 aprovadas):

- **Perfis** com nome, foto, nascimento, sexo biológico, altura e objetivo opcionais; programas, fichas, treinos, séries,
  recordes, preferências, exercícios personalizados, imagens importadas e a camada pessoal do catálogo (favorito, observações,
  descanso, arquivado, imagem preferida) são de cada perfil; a biblioteca de exercícios é compartilhada.
- **Isolamento no banco**: `ProfileId` em todas as tabelas pessoais, inclusive as filhas, com filtro global, carimbo nas
  inclusões e falha fechada (gravação em outro perfil ou sem perfil é recusada).
- **PIN opcional** (hash PBKDF2 com sal, código de recuperação, espera crescente após 5 erros); protege as telas, não o arquivo.
- **Telas**: criar o primeiro perfil, "Quem vai treinar?", PIN, lista de perfis, edição, aviso único "Agora o GymTrack tem
  perfis" no Início; avatar no Início (celular) e perfil no alto do menu lateral (computador). Trocar de perfil pausa o treino
  em andamento, encerra o cronômetro e pergunta antes de descartar uma ficha não salva.
- **Exclusão de perfil** definitiva, com backup oferecido antes, nome digitado e PIN; o último perfil não pode ser excluído.
- **Migração `AddProfiles`**: tudo o que já existia vai para o "Perfil principal", sem apagar nada (colunas antigas mantidas);
  conferida depois de migrar (chaves estrangeiras, integridade, contagem de linhas). Se a atualização falhar, o app não abre
  o banco e oferece restaurar a cópia de antes.
- **Backup formato 2** com todos os perfis e as fotos; backups antigos (formato 1) são convertidos para o Perfil principal.
- **Dados de exemplo** num perfil de exemplo próprio, removível por inteiro.

Adiados: peso inicial no perfil (entregue na 1.5, com o histórico de peso) e criptografia opcional do backup com senha (antes da
etapa 4).

## Versão 1.5 — corpo e peso (etapa 2 da evolução)

- **Histórico de peso e gordura corporal** por perfil: registro com data e hora (peso em kg ou lb, conforme as preferências, e
  gordura opcional), correção e exclusão. Gravado sempre em kg; peso de 20 a 400 kg (45 a 880 lb), gordura de 2% a 75%, sem
  data no futuro.
- **Evolução › Corpo** (celular e computador), com os mesmos períodos da Evolução de treino: último peso, variação, menor e maior
  peso do período, gordura corporal, registros no período, gráficos de peso e de gordura (último registro de cada dia), últimos
  registros e o **histórico completo** por mês, com a variação em relação ao registro anterior.
- **Peso inicial no perfil**: ao criar um perfil, o peso informado vira o primeiro registro; na edição, o último peso e o botão
  "Registrar". A confirmação de exclusão do perfil mostra quantos registros de peso serão apagados.
- **CSV de peso** (data, hora, peso em kg, gordura e origem) em Configurações, ao lado do CSV de treinos.
- **Migração `AddBodyMeasurements`**: só cria a tabela nova (`IProfileOwned`: filtro, carimbo e falha fechada); nada do que já
  existe muda. **Backup formato 3** com o peso de todos os perfis; backups dos formatos 1 e 2 continuam aceitos.
- **Origem de cada registro** (manual, arquivo, Health Connect, HealthKit; Samsung reservado) e identificador externo com índice
  único por perfil e origem: as importações das etapas 3 e 4 não duplicam registros, e os importados não são editáveis.
- **Dados de exemplo**: 16 pesagens em 8 semanas (4 com gordura), removidas junto com o perfil de exemplo.

Diferença em relação ao plano: em vez de linhas "tipo de medida + valor" (`MeasurementType`), cada medição é uma linha com uma
coluna por métrica (peso e gordura), para que a correção manual não precise manter pares de linhas. Outras medidas (cintura,
braço...) entram depois como colunas novas ou tabela própria, com migração.

## GymTrack 2.0 — fitness, saúde, nutrição e inteligência de treinamento (fases 1 a 7 entregues)

Implementação por fases, na ordem das dependências. Cada fase só é marcada como entregue com migração (quando há dados novos),
backup, telas do celular, documentação e os dois projetos de teste passando. As fases 1 a 5 também foram entregues no app para
computador, removido em seguida (veja "Só celular"): as menções a ele nessas fases são o registro do que foi feito na época.

| Fase | Conteúdo | Situação |
|---|---|---|
| 1 — Perfis | Experiência, objetivos (com ganho de peso), unidade na criação, metas diárias (passos, kcal, macros, fibras, água), resumo do perfil | **Entregue** (migração `AddProfileDetails`, backup formato 4) |
| 2 — Evolução corporal | Observações e tendência do peso, comparação de períodos, medidas corporais, fotos de evolução, composição corporal | **Entregue** (migração `AddBodyEvolution`, backup formato 5) |
| 3 — Saúde | Atividade diária e atividades físicas (manual, CSV, Health Connect), Evolução › Atividade, integrações nos dois apps | **Entregue com pendências externas** (migração `AddDailyActivity`, backup formato 6): Health Connect compilado, ainda não executado num aparelho; HealthKit não implementado (exige Mac) |
| 4 — Nutrição, hidratação e energia | Alimentos, refeições, metas × consumo, água, gasto basal e balanço energético | **Entregue** (migração `AddNutrition`, backup formato 7), sem biblioteca de alimentos pré-carregada até a decisão D9; telas do celular ainda não abertas num aparelho |
| 5 — Inteligência de treinamento | Recuperação estimada por grupo muscular, platôs, deload opcional, progressão com RPE/RIR | **Entregue** (sem migração: tudo derivado do histórico); telas do celular ainda não abertas num aparelho |
| 6 — Recursos avançados | Supersets/bi-sets, substituição temporária, aquecimento, anilhas, periodização | **Entregue** (migração `AddAdvancedTraining`, backup formato 8); telas do celular ainda não abertas num aparelho |
| 7 — Experiência final | Cartões configuráveis no Início, relatórios semanal, mensal e anual em PDF e CSV, lembretes locais opcionais, acessibilidade | **Entregue com pendências externas** (migração `AddDashboardAndReminders`, backup formato 9): lembretes do iOS escritos, não compilados (exige Mac); telas, alarmes e leitores de tela ainda não verificados num aparelho |

### Fase 1 — perfis (entregue)

- **Objetivos** renomeados para os do 2.0 (emagrecimento, hipertrofia, manutenção, condicionamento físico) e **ganho de peso**
  novo; "saúde e bem-estar" continua aceito para quem já tinha escolhido.
- **Experiência com musculação** (não informado, iniciante, intermediário, avançado): informativa, não muda regras de treino.
- **Unidade de peso na criação do perfil** (o peso inicial é lido nela) e na edição (grava a preferência do perfil).
- **Metas diárias** opcionais por perfil, com faixas conferidas no Domain e na restauração do backup; não são copiadas para um
  perfil novo nem sugeridas automaticamente. Telas próprias nos dois apps (Ajustes › Metas diárias e edição do perfil).
- **Resumo do perfil** (Ajustes › Resumo do perfil): dados pessoais, metas definidas, corpo e treino do perfil ativo.
- Fonte de ícones regerada com 124 glifos (água, alimentação, passos, câmera, fita métrica, relatório…) para as próximas fases.
- Migração `AddProfileDetails` só acrescenta colunas; backup formato 4 (formatos 1 a 3 continuam aceitos).

### Fase 2 — evolução corporal (entregue)

- **Peso**: observações; composição corporal opcional (massa magra, massa de gordura, massa muscular) com a regra "grava só o que
  foi medido, calcula na exibição e marca como calculada"; massa muscular nunca é estimada.
- **Tendência** (Domain, `WeightTrend`): média exponencial que respeita os dias entre pesagens, média móvel de 7 dias, variação
  contra a semana anterior, peso inicial e atual, variação total, evolução em 30/90/180/365 dias e comparação com o período
  anterior de mesma duração. Gráfico com o peso de cada dia e a tendência tracejada.
- **Medidas corporais**: 12 locais, uma linha por local e dia, histórico e gráfico por local, comparação entre datas; valor manual
  prevalece sobre importado sem somar.
- **Fotos de evolução**: galeria/arquivo → `IMediaStorage`, data, ângulo, observações, linha do tempo, comparação lado a lado com o
  peso de cada data; arquivos apagados com a foto ou com o perfil, quando nenhuma outra linha os usa.
- Migração `AddBodyEvolution` (colunas novas e duas tabelas; `BodyMeasurements` recriada pelo EF Core com os dados copiados);
  backup formato 5 (formatos 1 a 4 continuam aceitos); CSV de peso com as colunas novas; medidas no perfil de exemplo.
- Não incluído: medidas e fotos importadas de outros apps (a estrutura de origem já existe; a importação vem com a fase 3).

### Fase 3 — saúde (entregue com pendências externas)

- **Atividade diária** (`DailyHealthValues`): passos, distância, energia ativa e frequência cardíaca de repouso e média, uma linha
  por dia, métrica e **fonte**; para cada dia e métrica vale uma fonte só (digitado › Health Connect/HealthKit › Samsung
  reservado › arquivo), **nunca somadas** (`ActivitySourcePolicy`, Domain). Médias só com dias que têm dado.
- **Atividades físicas** (`ActivitySessions`): caminhada, corrida, bicicleta e outros 14 tipos, com início, fim e valores
  opcionais; digitadas (corrigíveis) ou importadas (só leitura, uma vez por registro da origem). A que coincide com um treino
  concluído do GymTrack é sinalizada, nunca somada.
- **Health Connect** (Android 14+, API do sistema, só leitura): escolha de categorias, permissões pedidas só ao ligar, tela de
  privacidade exigida pelo Health Connect, atualização ao abrir/voltar (no mínimo a cada 15 min) com espelho dos últimos 30 dias e
  recuperação de até 365 dias, histórico de 1, 2 ou 5 anos com a permissão própria (blocos de 30 dias, só acrescenta), permissões
  retiradas sem apagar nada, sincronização fixada no perfil de origem, **um perfil por aparelho**, registro de importações,
  desligar mantendo ou apagando e "Apagar dados importados". Peso, gordura e massa magra entram em `BodyMeasurements`.
- **CSV de atividade** (importar e exportar nos dois apps; mesmas colunas, formato do Excel pt-BR ou em inglês, reimportar não
  duplica, exclusão própria).
- **Telas**: Evolução › Atividade (hoje, 30 dias, gráficos, listas), dia, atividade física e Integrações, no celular e no
  computador (que não lê plataformas: os dados do celular chegam pelo backup, só leitura). Registros de peso importados ficam só
  leitura. Dados de exemplo com 30 dias de atividade e 3 atividades.
- **Correção**: campos inteiros aceitam separador de milhar ("9.500" passos = 9500, antes viravam 10) nos dois apps.
- Migração `AddDailyActivity` (só cria as quatro tabelas); backup formato 6 (formatos 1 a 5 continuam aceitos).
- **Pendências externas**: executar num aparelho Android 14+ real (permissões, tela de privacidade, dados reais); HealthKit (Mac
  com Xcode, conta Apple, iPhone — veja docs/integracoes-saude.md); declaração de apps de saúde e política de privacidade pública
  para a Google Play (D16, depende de autorização).
- Não incluído: Android 10 a 13 (a biblioteca Jetpack do Health Connect conflita com as dependências do MAUI; esses aparelhos usam
  o CSV), leitura em segundo plano, espelho de remoções com mais de 30 dias e arquivo exportado do app Saúde do iPhone.

### Fase 4 — nutrição, hidratação e energia (entregue; biblioteca de alimentos aguarda D9)

- **Alimentos** (`Foods` + camada pessoal `ProfileFoodStates`): personalizados por perfil, com nome, categoria (os grupos da
  TACO, suplementos e outros), descrição, unidade (g, ml ou unidade), quantidade de referência, calorias (obrigatórias) e
  proteínas, carboidratos, gorduras e fibras opcionais — vazio é "não informado", nunca zero. Busca sem acentos, categorias,
  favoritos e recentes; o alimento usado é arquivado, não apagado. Estrutura pronta para uma biblioteca versionada (`SeedKey`) e
  para micronutrientes (colunas anuláveis novas).
- **Diário** (`FoodEntries`): 8 refeições, quantidades fracionadas, snapshot dos valores em cada registro, correção da
  quantidade, da refeição e do dia, exclusão. Nutrientes = valor × quantidade ÷ referência, somados sem arredondar as parcelas;
  itens sem um nutriente aparecem à parte, e o nutriente que nenhum item informou aparece como "—".
- **Refeições**: copiar para outra refeição, refeições favoritas (salvar, aplicar com os valores atuais, renomear e excluir) e
  reutilizar as refeições dos últimos 30 dias.
- **Metas × consumo**: calorias, proteínas, carboidratos, gorduras, fibras e água (as metas da fase 1, sempre definidas pela
  pessoa); detalhes nutricionais com a distribuição das calorias (fatores de Atwater) e médias de 30 dias só dos dias registrados.
- **Água** (`WaterEntries`): meta em ml, atalhos de 200, 300 e 500 ml, outra quantidade, correção, exclusão, progresso e 30 dias.
- **Balanço energético** (calculado, nada gravado): metabolismo basal (Mifflin–St Jeor), energia ativa registrada ou estimada
  (Compêndio de 2024 e CADENCE-Adults), gasto total, consumo e saldo do dia e de 14 dias. Cada minuto conta uma vez entre
  treinos, atividades e passos; a tela diz o que falta (peso, altura, nascimento, sexo, idade abaixo de 18 anos) e marca tudo
  como estimativa. Fórmulas e referências em ARCHITECTURE.md e na própria tela.
- **Telas** nos dois apps: diário, alimentos, cadastro, registro, refeições, detalhes, água, balanço e Evolução › Nutrição. CSV do
  diário e da água. Perfil de exemplo com 14 dias de água e nenhum alimento (valores nutricionais de exemplo pareceriam reais).
- Migração `AddNutrition` (só cria as seis tabelas); backup formato 7 (formatos 1 a 6 continuam aceitos).
- **Decisão pendente (D9)**: biblioteca de alimentos pré-carregada. A TACO (4ª edição, NEPA/Unicamp, 597 alimentos) permite a
  reprodução com citação da fonte; incluí-la exige aprovação, conferência da licença, importação com `SeedKey` e a atribuição em
  `docs/licenses`. Até lá, o diário usa só os alimentos cadastrados pela pessoa.
- **Não verificado**: as telas do celular compilam com a validação de bindings (XamlC), mas não foram abertas num aparelho ou
  emulador; as do computador foram percorridas nos dois temas pelo teste de telas.
- Não incluído: leitura de código de barras, micronutrientes, importação de alimentos ou de nutrição de outros apps e
  plataformas de saúde.

### Fase 5 — inteligência de treinamento (entregue)

Regras, limites e exemplos em [docs/inteligencia-de-treino.md](docs/inteligencia-de-treino.md).

- **Recuperação muscular estimada** (Evolução › Treino › Recuperação muscular): fadiga residual por grupo a partir das séries de
  trabalho (grupo principal 1, secundários 0,5), do esforço (RPE/RIR), do tamanho da série e do tempo desde o treino, comparada
  com a sessão habitual da própria pessoa; faixas baixa, intermediária e elevada; **mapa corporal** próprio (frente e costas);
  grupos treinados recentemente e com maior recuperação (sem repetir grupos); previsão para a faixa elevada; distribuição semanal
  do estímulo comparada com as 4 semanas anteriores; fichas do programa ativo ordenadas pela recuperação dos grupos que
  trabalham, com a próxima do rodízio marcada e "Iniciar". A tela diz que é estimativa, não medida, e que nada impede treinar.
- **Estagnação por exercício**: nunca com uma sessão só (mínimo de 4 sessões em 3 semanas, uma nas últimas 3), métrica
  principal (1RM estimado, carga, repetições ou duração) e indicadores que fundamentam a classificação (carga, repetições com a
  mesma carga, volume, repetições em reserva, frequência). Na evolução do exercício e em lista na tela de recuperação.
- **Semana mais leve (deload)** informativa e opcional: cinco sinais (semanas sem semana mais leve, queda de desempenho,
  esforço percebido subindo, volume acima do habitual, treinos começando com recuperação baixa), cada um com valor e limite.
- **Progressão**: a dupla progressão passa a usar as duas últimas sessões, RPE/RIR e a tendência — redução de carga só depois
  de duas sessões abaixo da faixa, textos sobre a folga (RIR) e uma observação quando há estagnação ou queda. Sem esses dados, o
  resultado é idêntico ao anterior. Nada é aplicado sozinho.
- Sem migração, sem mudança no backup (formato 7) e nenhum dado novo gravado. Cores novas para as faixas (`Success`,
  `LightWarning`, `LightSuccess`; no computador, `RecoveryMidBrush` e `SuccessBrush`), repetidas em `Helpers/Palette`.
- **Não verificado**: as telas do celular compilam com a validação de bindings (XamlC), mas não foram abertas num aparelho ou
  emulador; as do computador foram percorridas nos dois temas pelo teste de telas.
- **Limitações**: os grupos secundários vêm do cadastro atual do exercício (as sessões não guardam os secundários); atividades
  importadas e passos não entram na recuperação; o cartão de recuperação no Início chegou na fase 7 (cartões configuráveis).

### Fase 6 — recursos avançados do treino (entregue)

Regras, limites e exemplos em [docs/recursos-avancados.md](docs/recursos-avancados.md).

- **Grupos** (bi-set, superset, tri-set, série gigante e circuito): exercícios vizinhos com o mesmo `GroupNumber`, códigos A1,
  A2…, tipo derivado do tamanho e dos músculos, descanso só no fim da rodada; juntar, separar e mover na ficha (numa ficha usada,
  cria versão) e só no treino do dia.
- **Troca de exercício só no treino**: sugestões do mesmo grupo muscular ordenadas por músculos secundários, equipamento, tipo,
  lateralidade, favoritos e histórico (inclusive trocas anteriores); o histórico guarda o exercício feito e o planejado.
- **Calculadoras**: séries de aquecimento em percentuais da carga (aplicáveis ao treino) e anilhas de cada lado da barra, com
  barra, anilhas, etapas e descanso configuráveis por perfil.
- **Periodização**: ciclos em fases (adaptação, hipertrofia, força, intensificação, recuperação e deload), com semanas,
  programa associado (nunca ativado sozinho), calendário por semana, encerrar e retomar.
- Migração `AddAdvancedTraining` (colunas anuláveis e duas tabelas); backup formato 8 (formatos 1 a 7 continuam aceitos).
- **Não verificado**: as telas compilam com a validação de bindings (XamlC), mas não foram abertas num aparelho ou emulador.

### Fase 7 — experiência final (entregue com pendências externas)

Regras, limites e exemplos em [docs/inicio-relatorios-lembretes.md](docs/inicio-relatorios-lembretes.md).

- **Início configurável**: 15 cartões — os 6 de antes (próximo treino, resumo, último treino, frequência, recordes recentes,
  evolução de cargas) e treino do dia, passos, calorias consumidas, calorias ativas, saldo energético, consumo de água, peso
  atual, evolução corporal e recuperação muscular. Cada perfil liga, desliga e ordena os cartões e escolhe de 1 a 6
  informações prioritárias para o Resumo. O padrão é o Início de antes, e os cartões novos começam desligados. Cartão escondido
  não é calculado; valor sem registro aparece como "—".
- **Relatórios** semanal, mensal e anual em Evolução: treinos e consistência, séries por grupo muscular, recordes, evolução de
  força, atividade, alimentação, água, corpo e medidas e metas diárias, com a comparação justa no período em andamento.
  **PDF** gerado no próprio app, sem biblioteca nem serviço externo (fontes embutidas em subconjunto, texto pesquisável,
  estrutura marcada para leitores de tela) e **CSV** com os mesmos números.
- **Lembretes locais**, todos opcionais e desligados de início: treino, água, registro de peso, café da manhã, almoço,
  jantar e resumo semanal. Contra o excesso: água de 2 em 2 a de 4 em 4 horas e no máximo 8 por dia; até 60 avisos em 7
  dias; prioridade ao resumo, ao treino, ao peso e às refeições; o aviso do dia sai quando já não faz sentido. Perfis com PIN
  recebem texto genérico. O toque abre a tela certa no perfil certo. No Android, alarmes inexatos (sem a permissão de alarme
  exato) e reagendamento depois de religar o aparelho; no iOS, notificações locais de calendário. O cronômetro de descanso
  continua com as regras de antes.
- **Acessibilidade**: títulos marcados, ícones decorativos fora da leitura de tela, recordes, setas de tendência e séries
  concluídas faladas, gráficos e calendário descritos em texto, dicas faladas nos campos, chips que dizem se estão
  selecionados e áreas de toque de 44 nos controles pequenos do treino.
- Migração `AddDashboardAndReminders` (duas colunas anuláveis e a tabela `Reminders`); backup formato 9 (formatos 1 a 8
  continuam aceitos).
- **Não verificado**:
  - O código dos lembretes do iOS foi escrito, mas não compilado (sem Mac neste ambiente).
  - As telas novas compilam com a validação de bindings (XamlC), mas não foram abertas num aparelho ou emulador.
  - Os alarmes não foram disparados num aparelho real.
  - A leitura com TalkBack e VoiceOver não foi testada.
- **Limitações**:
  - A agenda vale para até 7 dias e é renovada quando o app abre.
  - No Android, os avisos podem chegar alguns minutos depois do horário.
  - Só há lembretes para as três refeições principais.
  - O aviso do resumo semanal não traz os números, só abre o relatório.
  - Os gráficos são lidos só pela descrição em texto.
  - O PDF não leva fotos de evolução.

## Só celular — remoção da versão para computador

O GymTrack passa a ser desenvolvido só para celular: o Android vem primeiro e o iOS continua compatível.

- **Removidos**: os projetos `GymTrack.Desktop` (Avalonia 12, 170 arquivos) e `GymTrack.Desktop.Tests` (11 arquivos), os scripts
  `tools/publish-desktop.sh` e `tools/publish-desktop.ps1`, as entradas da solução e os pacotes usados só por eles (Avalonia,
  Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter, Avalonia.Headless.XUnit,
  LiveChartsCore.SkiaSharpView.Avalonia, Microsoft.Extensions.DependencyInjection e xunit.v3).
- **Código compartilhado**: `OverviewText.DeleteSummary` perdeu o parâmetro com a palavra do aparelho ("computador"); os
  provedores genéricos de reserva do celular (`NullRestTimerPlatform`, `UnsupportedFileExporter`), que só serviriam a outro
  alvo, saíram, e o `MauiProgram` dá erro de compilação em qualquer alvo que não seja Android ou iOS.
- **Dados**: nada mudou no banco, nas migrações, nas regras nem no backup (formato 7), então não há migração. Um backup do app
  para computador restaura no celular (passo a passo no README), e um teste novo confirma que backups dos formatos 2 a 6
  (simulados tirando de um backup atual o que veio depois de cada formato) continuam restaurando, só com o que trazem.
- **Mantidos**: Domain, Application e Infrastructure como projetos separados (as regras não dependem de EF Core nem de MAUI, e
  os testes rodam sem as cargas de trabalho do MAUI); a normalização de caminhos com barra invertida, para backups antigos; e o
  `UnavailableHealthDataProvider` (Android 10 a 13 e iOS).

## Sincronização entre aparelhos (opcional) — etapas S1, S2 e S3 entregues; servidor ainda não publicado

O objetivo é usar o mesmo perfil em mais de um celular. A sincronização fica desligada por padrão, a conta é só uma chave (sem
e-mail nem senha) e tudo é cifrado de ponta a ponta. As decisões D17 a D22 foram aprovadas, e o protocolo está em
[docs/sincronizacao.md](docs/sincronizacao.md).

| Etapa | Entrega | Situação |
|---|---|---|
| S0 | Decisões, CLAUDE.md e documentação | Entregue com a S1 (os textos de privacidade mudaram na S3) |
| S1 | Regras, documentos, chave da conta, cifra e aplicação no SQLite, sem rede | **Entregue** |
| S2 | Servidor `src/GymTrack.Server` (ASP.NET Core e Postgres), testado contra um Postgres local | **Entregue**, sem publicação |
| S3 | Migração `AddSync`, motor de sincronização, tela, permissão `INTERNET` e textos de privacidade | **Entregue**; só liga num build com o endereço do servidor |
| S4 | Neon e Render grátis (D20 revista em 29/12/2026), publicação da API, página de exclusão e política de privacidade | **Preparada** (imagem, `render.yaml` e guia na seção 14 de docs/sincronizacao.md); publicar precisa do dono do projeto |
| S5 | Build Release, Play Console e teste fechado no celular | Precisa do dono do projeto |

**O que a S1 entregou:**
- **Documentos.** Cada documento tem nome estável e JSON canônico. A biblioteca é ligada pela chave e os itens próprios pelo id.
- **O que sai e o que fica.** Treino em andamento, exemplo, dados de plataforma de saúde, fotos, lembretes, recordes, PIN,
  foto do perfil e preferências do aparelho ficam no celular.
- **Cifra.** Chave da conta com verificação de digitação, derivação HKDF e envelope AES-256-GCM com Deflate, tudo com a
  criptografia do próprio .NET.
- **Aplicação.** Os documentos recebidos são aplicados com as regras do app:
  - exclusão de algo usado vira arquivamento;
  - referência que falta espera;
  - dois programas ativos ou versões com o mesmo número se resolvem igual nos dois aparelhos;
  - os recordes são recalculados.
- **Testes.** 56 casos de unidade e 16 de integração com dois "aparelhos".
- **O que ainda não existe.** O app não usa rede, não pede permissão nova e não tem tela de sincronização.

**O que a S2 entregou** (detalhes na seção 11 de docs/sincronizacao.md):
- **Servidor.** `src/GymTrack.Server` é uma API ASP.NET Core 10 sem interface, com EF Core e Npgsql e três tabelas
  (contas, aparelhos e documentos). Ele guarda só envelopes cifrados e hashes: nada legível, sem IP e sem conteúdo nos
  registros.
- **Contas e aparelhos.** A conta é criada só com a chave. Cada aparelho tem um token que pode ser revogado, e a conta vai
  até 20 aparelhos. Dá para ver o uso, desconectar um aparelho e excluir a conta.
- **Documentos.** O envio vai em lotes, com a versão esperada de cada documento: conflito volta para o app decidir. A cota é
  de 25 MB por conta (D22), e a leitura vem em páginas com cursor.
- **Proteção.**
  - Só HTTPS, com limite de tamanho do corpo.
  - Limites de requisições por IP e por conta, e de contas novas por IP e no total.
  - Cabeçalhos de segurança e um papel do banco que só lê e grava as três tabelas.
  - Comando `migrate`, que aplica as migrações e dá esse papel.
- **Exclusão de conta.** A página `/excluir-conta/`, exigida pelo Google Play, calcula as credenciais no navegador: a chave
  não sai dele. Contas sem acesso por 365 dias são excluídas sozinhas.
- **Testes.** 49 casos contra um PostgreSQL local, um deles no Kestrel de verdade, e 4 em Node para o cálculo da página.

**O que a S3 entregou** (detalhes na seção 12 de docs/sincronizacao.md):
- **Estado.** A migração `AddSync` cria o vínculo do perfil com a conta, o estado de cada documento e os recebidos que esperam.
  As três tabelas são do perfil e ficam fora do backup. A chave e o token ficam no armazenamento seguro do sistema.
- **Motor.** Detecta as mudanças por hashes, lê a conta em páginas, decide pelo carimbo (ou pelo lado escolhido até a
  primeira leitura completa) e envia com a versão esperada. Também:
  - tenta de novo o que espera outro dado;
  - publica de novo o que ficou em uso;
  - recomeça se a conta foi recriada;
  - avisa quando a conta enche;
  - espera mais a cada falha seguida e respeita o `Retry-After`.
- **Tela.** Em Configurações › Sincronização entre aparelhos:
  - criar uma conta ou entrar com a chave, escolhendo qual lado vale;
  - ver e copiar a chave;
  - "Sincronizar agora", com o estado;
  - aparelhos e espaço;
  - desligar e excluir a conta.
- **Gatilhos.** Abrir o app (no máximo a cada 30 minutos), terminar um treino e o botão. Nada roda com o app fechado.
- **Build.** `-p:GymTrackSyncServer=https://…` liga a sincronização e a permissão `INTERNET`. Sem a propriedade, o app continua
  100% offline, e os textos de privacidade dizem isso.
- **Testes.** 43 casos de unidade, 22 de integração com dois aparelhos e um servidor em memória, e 8 com o cliente HTTP do app,
  3 deles contra o servidor real num PostgreSQL local.

**Pendências conhecidas:**
- O AES-GCM, o armazenamento seguro e a tela ainda precisam ser executados num Android e num iPhone reais. O iOS não foi
  compilado neste ambiente.
- Fotos e dados de plataformas de saúde ficam para depois (D21).
- O servidor ainda não foi publicado nem executado no Neon e no Render (S4). A imagem foi testada num contêiner, com a CPU
  limitada como no plano grátis do Render. O prazo de 365 dias para contas abandonadas precisa entrar na política de
  privacidade (D16).
- Antes de publicar no iOS, o dono do projeto precisa rever a declaração de criptografia para exportação
  (`ITSAppUsesNonExemptEncryption`), porque o app passou a cifrar dados de ponta a ponta.

## Próximas etapas da evolução (plano aprovado)

Cada etapa termina com os dois projetos de teste passando e uma versão utilizável. Depois da etapa 1, as etapas 2, 3 e 6 podem
andar em paralelo.

| Etapa | Entrega | Depende de |
|---|---|---|
| ~~2 — Corpo e peso~~ | Entregue na 1.5: histórico de peso e gordura corporal, Evolução › Corpo, CSV de peso | 1 |
| ~~3 — Passos manuais e por arquivo~~ | Entregue na fase 3 do 2.0: atividade diária digitada e por CSV, Evolução › Atividade | 1; D15 |
| ~~4 — Health Connect~~ | Entregue na fase 3 do 2.0 (Android 14+; falta executar num aparelho real e publicar a política de privacidade, D16) | 3; D6, D7, D12, D13, D16 |
| 5 — HealthKit | Leitura no iPhone (exige Mac, iPhone e conta Apple); contrato e regras já prontos | 4 |
| ~~6 — Alimentação~~ | Entregue na fase 4 do 2.0 com alimentos próprios; a TACO depende da decisão D9 | 1; D9 |
| ~~7 — Energia e balanço~~ | Entregue na fase 4 do 2.0: gasto basal estimado + energia ativa, sem dupla contagem, marcado como estimativa | 2, 3 e 6; D14 |
| 8 — Atividades importadas | Health Connect e sobreposição com treinos entregues na fase 3; faltam HealthKit e o arquivo do app Saúde | 4 ou 5, e 7 |
| 9 — Samsung Health Data SDK (condicional) | Só com parceria aprovada e necessidade não coberta pelo Health Connect | D8 |

## Próximos passos recomendados

1. **Testar em um celular real** (Android 10+). A interface foi conferida em emulador Android 12 com CPU emulada por software
   (lento, mas fiel ao layout); desempenho e cronômetro com tela bloqueada devem ser validados no aparelho. Num Android 14+,
   conferir também o Health Connect: pedido de permissões, tela de privacidade, atualização, histórico e dados do Samsung Health,
   e abrir as telas de alimentação, água e balanço (fase 4), de recuperação muscular (fase 5), dos grupos, trocas,
   calculadoras e ciclos (fase 6) e do Início configurável, dos relatórios e dos lembretes (fase 7), que ainda não foram vistas
   num aparelho. Nos lembretes, conferir o horário com a economia de bateria ligada, depois de religar o aparelho e o toque
   que abre a tela certa.
2. **Chave de assinatura própria** antes de usar o app no dia a dia (atualizações exigem a mesma chave — ver README).
3. **Imagens reais dos exercícios** com licença verificável (domínio público, CC0/CC BY com atribuição real ou fotos próprias):
   arquivos em `Resources/Raw/media/bundled/exercises/` + entradas em `Seed/media-manifest.json` (incrementar `version`).
4. **Acessibilidade**: a fase 7 marcou títulos, ícones, gráficos, campos e chips; falta percorrer o app com TalkBack e VoiceOver
   num aparelho, avaliar áreas de toque de 48 dp no Android (hoje 44) e a navegação ponto a ponto nos gráficos.
5. **Usar o peso do usuário nos exercícios com peso corporal** (o histórico de peso existe desde a 1.5): volume e 1RM corretos
   em exercícios com peso corporal, peso corporal + carga e assistidos. É mudança de regra: exige decidir como tratar os
   treinos antigos (por exemplo, guardar no snapshot da sessão o peso vigente no dia) e recalcular os recordes.
6. **Exportar/importar uma ficha isolada** (JSON) para compartilhar treinos.
7. "Repetir uma sessão anterior" como treino livre (os supersets e bi-sets chegaram na fase 6 do 2.0).
8. **iOS**: gerar e testar em um Mac/iPhone (fluxo completo de treino, cronômetro com tela bloqueada, backup pelo app Arquivos,
   lembretes locais e o toque neles, PDF dos relatórios);
   depois, Live Activities para mostrar a contagem regressiva na tela de bloqueio (extensão em Swift) e layout para iPad.
9. **Modelo compilado do EF Core** (`dotnet ef dbcontext optimize --precompile-queries`) antes de migrar para o .NET 11,
   quando o iOS passa a usar o runtime CoreCLR e o interpretador Mono deixa de existir.

## Funcionalidades futuras (arquitetura preparada, não implementadas)

| Funcionalidade | Como a arquitetura ajuda |
|---|---|
| Gravar treinos no Health Connect | A leitura foi entregue na fase 3; gravar os treinos do GymTrack como "exercise sessions" exigiria permissões de escrita próprias e cuidado para não importá-los de volta |
| Smartwatch (Wear OS) | Cronômetro baseado em horário de término (UTC) e casos de uso independentes da UI |
| Sincronização entre aparelhos | Em construção (S1, S2 e S3 entregues): documentos, cifra de ponta a ponta, aplicação, servidor, motor e tela prontos; falta a publicação (S4), preparada para o Render. Veja a seção acima. |
| Fotos e dados de saúde na sincronização | Depois da primeira versão (D21): fotos cifradas como documentos próprios; dados de saúde só para o recurso que a pessoa vê |
| ~~Outras medidas corporais e fotos de evolução~~ | Entregues na fase 2 do 2.0 (`BodyCircumferences`, `ProgressPhotos`) |
| Desbloqueio por biometria, backup e mescla de um único perfil | Perfis com PIN e backup com todos os perfis (formato 2 em diante) já separam os dados por `ProfileId` |
| IA para análise de desempenho | Séries planas (`SetRecord`, com RPE/RIR) e as análises locais da fase 5 (recuperação, tendência, deload) já calculadas no domínio |
| Versão web | Domain/Application são bibliotecas .NET puras, sem dependência de MAUI |
| ~~Versão Windows / Mac~~ | Entregue na 1.3 como app Avalonia e removida depois: o GymTrack é só para celular |
| GIFs e vídeos demonstrativos | `ExerciseMedia.MediaType` já prevê `Gif` e `Video` |

## Limitações conhecidas

- O PIN protege as telas do perfil, não o arquivo do banco: quem tem acesso à pasta de dados (ou a um backup) lê os dados
  sem o PIN. O backup ainda não é criptografado.
- Restaurar um backup substitui **todos** os perfis do destino; ainda não é possível restaurar ou mesclar um único perfil.
- As colunas antigas de preferências e da camada pessoal dos exercícios continuam no banco, sem uso, até uma migração de
  limpeza aprovada à parte.
- Lembretes: a agenda cobre até 7 dias e é renovada ao abrir o app; sem abrir o GymTrack por mais tempo, os avisos param. No
  Android, os alarmes são inexatos (alguns minutos de atraso; mais com a economia de bateria de alguns fabricantes).

Da 1.0.0:

- Sete exercícios ainda usam **placeholders identificados** (sem imagem livre verificável que mostre exatamente o movimento);
  os outros 94 têm ilustrações com licença livre (créditos em `docs/licenses/imagens-exercicios.md`).
- APK assinado com a chave de depuração do SDK.
- Exercícios com peso corporal não somam o peso do usuário ao volume (registrado desde a 1.5, mas ainda fora do cálculo).
- Alguns fabricantes encerram serviços em segundo plano de forma agressiva; se o aviso de fim do descanso atrasar com a tela bloqueada,
  desative a otimização de bateria para o GymTrack.
- Android (API 29+, arm64 e x86_64) testado em emulador; iOS (15+, somente iPhone) implementado, mas ainda não executado.
- No iOS: sem contagem regressiva na tela de bloqueio (apenas o aviso no fim do descanso); som e vibração da notificação seguem
  os ajustes do sistema, e vibração sem som só acontece com o app aberto.
