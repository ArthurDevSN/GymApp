# Início, relatórios e lembretes (GymTrack 2.0, fase 7)

Tela inicial configurável, relatórios semanal, mensal e anual (com PDF e CSV), lembretes locais opcionais e melhorias de
acessibilidade. Tudo funciona sem internet e sem serviço externo. Cada perfil tem seus próprios cartões e lembretes, e
os dois entram no backup. Nada aqui altera treinos, fichas, metas ou cargas.

Código:

- Início: `Domain/Services/Dashboard.cs`, `Application/Services/DashboardService.cs`, `Application/Text/HomeText.cs`,
  `Mobile/ViewModels/HomeViewModels.cs` e `DashboardViewModel.cs`.
- Relatórios: `Domain/Services/Reports.cs`, `Application/Services/ReportService.cs`, `ReportCsv.cs` e
  `Application/Text/ReportText.cs`.
- PDF: `Infrastructure/Reports/` (`ReportPdfRenderer`, `PdfDocument`, `TrueTypeFont`).
- Lembretes: `Domain/Entities/Reminder.cs`, `Domain/Services/Reminders.cs`, `Application/Services/ReminderService.cs`,
  `Application/Text/ReminderText.cs`, `Mobile/Services/ReminderServices.cs`, `Platforms/Android/AndroidReminders.cs` e
  `Platforms/iOS/IosReminders.cs`.
- Acessibilidade: `Application/Text/ChartText.cs` e os estilos em `Resources/Styles/Styles.xaml`.

Testes:

- Unidade: `HomeAndReminderRulesTests.cs`, `ReportRulesTests.cs` e `AccessibilityTextTests.cs`.
- Integração: `HomeTests.cs`, `ReportTests.cs` (inclui `ReportPdfTests`) e `ReminderTests.cs`.

## 1. Início configurável

### Cartões

| Cartão | O que mostra |
|---|---|
| Próximo treino | Programa ativo, treino sugerido e as outras fichas |
| Treino do dia | Fichas marcadas para hoje, treino concluído e fase do ciclo |
| Resumo | Os indicadores escolhidos e a sequência de semanas |
| Último treino | O treino finalizado mais recente |
| Frequência | Calendário de treinos das últimas 16 semanas |
| Recordes recentes | Recordes superados nos últimos 30 dias |
| Evolução de cargas | Melhor carga dos exercícios mais frequentes |
| Passos | Passos de hoje, meta e média de 7 dias |
| Calorias consumidas | Calorias e proteínas do diário de hoje |
| Calorias ativas | Energia ativa de hoje, registrada ou estimada (a estimativa vem identificada) |
| Saldo energético | Consumo menos o gasto estimado de hoje (sempre identificado como estimativa) |
| Consumo de água | Água de hoje, meta e registro rápido |
| Peso atual | Último peso registrado e tendência da semana |
| Evolução corporal | Tendência do peso, gordura corporal e medidas |
| Recuperação muscular | Estimativa por grupo muscular e treino sugerido |

### Padrão e personalização

- **Padrão.** Sem nada gravado, o Início é o de antes da fase 7: Próximo treino, Resumo, Último treino, Frequência,
  Recordes recentes e Evolução de cargas, com os quatro indicadores de antes (treinos na semana, treinos no mês, tempo
  no mês e volume no mês). Os cartões novos começam escondidos, para não sobrecarregar a tela.
- **Configurações › Tela inicial** (ou o botão do Início):
  - ligar e desligar cada cartão;
  - mudar a ordem (subir e descer);
  - escolher de 1 a 6 indicadores do Resumo, na ordem;
  - "Restaurar padrão".
- **Cálculo.** Um cartão escondido não é calculado. Valor de hoje sem registro aparece como "—": vazio não é zero.

### Indicadores do Resumo

Treinos na semana, treinos no mês, tempo no mês, volume no mês, semanas seguidas, tempo total treinado, recordes no mês,
passos de hoje, calorias de hoje, proteínas de hoje, energia ativa de hoje, saldo energético de hoje, água de hoje e peso
atual.

### Como é guardado

São duas colunas de texto em `ProfileSettings`:

- `DashboardCards` (até 400 caracteres): chaves na ordem da tela, separadas por ";", com "-" antes das escondidas.
  Exemplo: `next-workout;summary;-steps`.
- `DashboardIndicators` (até 200 caracteres): chaves separadas por ";".

Nulo significa o padrão. Os números do enum só ordenam o catálogo e nunca são gravados.

- **Leitura do banco (tolerante).** Chave desconhecida ou repetida é ignorada. Um cartão que falta entra escondido no
  fim.
- **Restauração do backup (estrita).** `DashboardLayout.IsValid` recusa o layout inválido.

## 2. Relatórios

Ficam em Evolução, no botão "Relatórios" da barra e no cartão do topo da tela. O toque no lembrete do resumo semanal
abre o relatório da semana.

### Períodos

- **Semana.** Começa no primeiro dia da semana do perfil.
- **Mês e ano.** O mês e o ano do calendário.
- **Navegação.** Para trás até 2000; para a frente, até o período de hoje.
- **Período em andamento.** É parcial ("até hoje") e a tela avisa.

### Comparação

- **Período terminado.** Compara com o período anterior inteiro.
- **Período em andamento.** Compara só com os primeiros dias do anterior, em mesmo número. Por exemplo, 1º a 5 de
  dezembro se compara com 1º a 5 de novembro. Assim, totais como treinos e volume ficam justos.
- **Evolução de força.** Compara a melhor marca de cada período inteiro.

### Seções

1. **Treinos.**
   - Treinos, dias com treino, tempo de treino, duração média e volume.
   - Média por semana e semanas com treino (consistência).
   - Gráfico de treinos por dia (semana), por semana (mês) ou por mês (ano).
2. **Séries por grupo muscular.** Séries concluídas, sem as de aquecimento.
3. **Recordes.**
   - Recordes superados no período. A primeira marca de um exercício não conta.
   - A tela mostra os 8 principais; o PDF e o CSV trazem todos.
4. **Evolução de força.** O maior 1RM estimado de cada exercício contra o do período anterior.
5. **Atividade.**
   - Passos no total e por dia, com a meta.
   - Dia com mais passos e dias com passos registrados.
   - Distância e calorias ativas.
6. **Alimentação.** Médias dos dias registrados (calorias, proteínas e demais nutrientes) e dias registrados.
7. **Água.** Média por dia registrado e meta.
8. **Corpo e medidas.**
   - Peso da última pesagem e pesagens.
   - Variação da tendência do peso (identificada como estimativa).
   - Gordura corporal informada e medidas.
9. **Metas diárias.** Dias que atingiram ou ficaram perto de cada meta definida. Sem meta definida, nada é inventado.

Médias usam só os dias com registro. Um dia sem registro não vira zero, e um valor não informado aparece como "Sem
registro" ou "Não informado".

### PDF

- **Gerador.** Feito no próprio app (`ReportPdfRenderer`), sem biblioteca nem serviço externo: PDF 1.7 em A4.
- **Fontes.** Inter Regular, SemiBold e Bold, embutidas como subconjunto (só os caracteres usados) com mapa Unicode,
  para o texto poder ser copiado e pesquisado. As fontes vêm de `Mobile/Resources/Fonts`, ligadas como recurso do
  `GymTrack.Infrastructure` (licença OFL, sem cópia duplicada no repositório).
- **Acessível.** O PDF é marcado:
  - estrutura de títulos (H1, H2) e parágrafos;
  - o gráfico como figura com texto alternativo;
  - idioma pt-BR e o título do documento exibido;
  - cabeçalhos e rodapés ("Página X de Y") como artefatos, que o leitor de tela pula.
- **Paginação.** Uma seção que continua na página seguinte repete o título com "(continuação)".
- **Salvar ou compartilhar.** Como no backup e nos CSV, o app pergunta se o arquivo `gymtrack-relatorio-…pdf` vai para
  a pasta do GymTrack no aparelho ou para a folha de compartilhamento do sistema. Nenhum envio é automático.

### CSV

- Mesmo conteúdo do relatório: uma linha por indicador, com o valor do período, o do trecho comparado e a unidade.
- ";" como separador e vírgula decimal, como os outros CSV do app.
- Campo vazio significa sem registro, nunca zero.
- As primeiras linhas trazem as datas; depois vêm as seções e as barras do gráfico.

## 3. Lembretes locais

Ficam em Configurações › Lembretes, separados por perfil. Todos começam **desligados**, e nada é gravado até a pessoa
ligar um deles. Os avisos são criados no próprio aparelho, sem internet nem servidor.

### Tipos e horários sugeridos

| Lembrete | Sugestão ao ligar | Não aparece no dia quando… |
|---|---|---|
| Treino | 18:00, de segunda a sexta | o treino de hoje foi finalizado ou está em andamento |
| Água | 09:00 às 21:00, a cada 3 horas, todos os dias | a meta de água do dia foi atingida |
| Registro de peso | 07:30, segunda | já há peso registrado hoje |
| Café da manhã, almoço e jantar | 08:00, 12:30 e 20:00, todos os dias | a refeição já tem alimento registrado hoje |
| Resumo semanal | 19:00, domingo (um único dia) | sempre aparece |

O lembrete de treino oferece "Usar os dias das fichas", com os dias marcados nas fichas do programa ativo.

### Regras e limites contra excesso

- **Água.** Intervalo de 2, 3 ou 4 horas, entre 6h e 22h, e no máximo 8 avisos por dia. A regra é a mesma na tela e
  na restauração do backup (`ReminderRules.Validate`). O banco também tem checagens equivalentes.
- **Agenda.** Cobre os próximos 7 dias, com no máximo 60 avisos somando todos os perfis. O iOS guarda até 64
  notificações pendentes por app, e o cronômetro de descanso usa uma.
- **Prioridade.** Quando o limite aperta, entram primeiro o resumo semanal, o treino, o peso e as refeições. A água
  preenche as vagas que sobram, das mais próximas para as mais distantes.
- **Quando a agenda é refeita.**
  - Ao entrar num perfil.
  - Ao voltar para o app e ao sair dele.
  - Ao mudar um lembrete.
  - Ao criar ou renomear um perfil, ligar ou tirar o PIN e carregar ou remover o exemplo, porque o texto dos avisos
    depende do nome, do PIN e de quantos perfis há no aparelho.
  - Depois de restaurar um backup ou excluir um perfil.
- **Pedidos seguidos.** Viram uma execução só.
- **Sem permissão de notificações.** Nada fica agendado, e a tela avisa com o botão "Permitir notificações", que abre
  as configurações do sistema.
- **App fechado por muitos dias.** Os avisos param quando a agenda guardada termina. A tela diz que a agenda é renovada
  sempre que o app é aberto.

### Privacidade e vários perfis

- **Perfil com PIN.** O aviso diz só "GymTrack: Lembrete de um perfil protegido por PIN.", sem nome nem assunto.
- **Mais de um perfil no aparelho.** O título começa pelo primeiro nome do perfil ("Ana: Hora de beber água").
- **Tela de bloqueio do Android.** O canal é privado: aparece só "GymTrack · Lembrete".

### Toque no aviso

- **O que abre.** Água abre o dia na tela de água; refeição, o diário do dia; peso, o registro de peso; resumo semanal,
  o relatório da semana que termina no dia do aviso (ou da que acabou de terminar, quando o aviso cai no primeiro dia
  da semana do perfil). Treino só abre o app, porque o Início já mostra o treino do dia.
- **Outro perfil aberto, ou app fechado.** O pedido espera até 10 minutos pela entrada no perfil do aviso, PIN
  incluído.

### Plataformas

- **Android.**
  - Um alarme inexato por aviso (`setAndAllowWhileIdle`): dispensa a permissão de alarme exato e pode atrasar alguns
    minutos para poupar bateria.
  - Canal "Lembretes" (importância padrão).
  - A agenda fica num arquivo privado do app e é refeita depois de religar o aparelho, atualizar o app ou mudar o
    relógio ou o fuso. Por isso o manifesto declara `RECEIVE_BOOT_COMPLETED` e dois receptores não exportados.
- **iOS.**
  - Notificações locais agendadas pelo calendário (`UNCalendarNotificationTrigger`, identificadores
    `gymtrack.reminder.N`), mantidas pelo próprio sistema.
  - O toque é tratado no `RestNotificationDelegate`.
  - Esse código ainda não foi compilado nem testado num Mac.
- **Cronômetro de descanso.** Continua com as regras de antes (canais, identificadores e tela de bloqueio) e não foi
  alterado.

### Como é guardado

Tabela `Reminders` (dado pessoal, `IProfileOwned`):

- Colunas: tipo, refeição, ligado, horário em minutos, dias da semana (bits), intervalo e último horário da água, criado
  e alterado.
- No máximo um lembrete por tipo e perfil, e um por refeição.
- Checagens no banco para tipo, horário, dias, refeição só no lembrete de alimentação e intervalo só na água.

## 4. Acessibilidade

- **Títulos.** Os estilos `H1`, `H2` e `SectionTitle` são cabeçalhos para o TalkBack e o VoiceOver (navegação por
  títulos).
- **Ícones decorativos.** O estilo `Icon` (e os derivados `IconAccent` e `IconMuted`) fica fora da leitura de tela.
  Ícone que informa algo sozinho (recorde, série concluída ou não) tem descrição própria e
  `AutomationProperties.IsInAccessibleTree="True"`.
- **Setas de tendência.** São faladas como texto:
  - na série do treino, "Última vez: 80 kg × 8. Agora: melhor desempenho";
  - na comparação de treinos, o valor novo seguido de "melhor desempenho", "desempenho menor" ou "mesmo desempenho".
- **Gráficos e calendário.**
  - Os gráficos de Evolução, do progresso do exercício, das medidas e da nutrição têm descrição em texto
    (`ChartText.Describe`): o período, o maior, o menor e o último valor.
  - Só entram valores registrados; a linha de tendência, que é estimativa, fica de fora.
  - O calendário de treinos se descreve sozinho ("treino em 34 de 112 dias…").
  - A barra de anilhas e a barra de fases do ciclo ficam fora da leitura, porque o texto ao lado traz os mesmos dados.
  - O mapa corporal já tinha descrição e a lista equivalente.
- **Campos e controles.**
  - Chaves liga/desliga e caixas de seleção dizem o nome.
  - Campos de número, data e horário usam `SemanticProperties.Hint`. No Android, o MAUI coloca a dica só na leitura
    de tela, sem trocar o texto de exemplo nem atrapalhar a edição. Exemplos: "Carga em kg, série 2" e "Repetições,
    aquecimento".
  - O selo do tipo da série diz "Série 2. Mudar o tipo da série".
- **Chips.**
  - Dizem se estão selecionados ("segunda, selecionado"). Os dias abreviados são falados por extenso.
  - A área de toque chega a 44 de altura sem mudar o desenho: o espaço até o próximo chip também recebe o toque.
- **Áreas de toque.** O botão "Aplicar" da sugestão de carga, os campos de RPE e RIR e o botão de ativar o programa do
  ciclo passaram a ter 44 de altura.
- **Imagens.**
  - Miniaturas e fotos de perfil ao lado do nome ficam fora da leitura.
  - Foto de evolução e imagem ampliada têm descrição.
  - A miniatura do exercício no treino diz "Ampliar a imagem do exercício".

## 5. Dados e backup

- **Formato 9.** O backup inclui os lembretes e o layout do Início.
- **Restauração.** Valida cada lembrete com as mesmas regras da tela, o dono e a chave única por tipo e refeição.
  Também valida o layout com `DashboardLayout.IsValid`.
- **Backups antigos.** Continuam aceitos, e os dados novos ficam no padrão.
- **Depois de restaurar.** A agenda de lembretes é refeita a partir dos perfis restaurados.
- **Exclusão de perfil.** Apaga os lembretes do perfil, e eles saem da agenda.

## 6. Limitações conhecidas

- **iOS.**
  - O agendamento e o toque nos lembretes estão escritos, mas não foram compilados nem testados (exige um Mac com
    Xcode).
  - O app Saúde continua indisponível (`UnavailableHealthDataProvider`).
- **Horário dos avisos.** No Android, os alarmes inexatos podem chegar alguns minutos depois. No modo de economia de
  bateria de alguns fabricantes, podem atrasar mais.
- **Agenda finita.** Cobre até 7 dias, ou menos com muitos avisos de água. Sem abrir o app, os avisos param quando ela
  acaba.
- **Testes no aparelho.** A leitura de tela (TalkBack e VoiceOver) foi configurada pelas propriedades do MAUI 10, mas
  não foi testada num aparelho real neste ambiente.
- **Áreas de toque.** Os botões de ícone seguem com 44 de largura e altura (o padrão do iOS; o Android recomenda 48).
- **Gráficos.** Os do LiveCharts são lidos só pela descrição em texto: não há navegação ponto a ponto.
