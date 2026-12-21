# Inteligência de treinamento (GymTrack 2.0, fase 5)

Como o GymTrack estima a recuperação muscular, reconhece estagnação, sugere uma semana mais leve (deload) e propõe a
carga do próximo treino. As regras ficam no Domain (`Analytics/MuscleRecovery.cs`, `Analytics/TrainingTrends.cs`,
`Services/Planning.cs`); os textos que a pessoa lê, em `Application/Text/TrainingText.cs`.

## Princípios

- **Estimativa, não medida.** O app não mede a recuperação do corpo: sono, alimentação, estresse, doença e como a pessoa se
  sente não entram. A tela diz isso no topo e chama tudo de "estimativa".
- **Só informativo.** Nenhuma sugestão impede iniciar um treino, e nada altera fichas, programas ou cargas sozinho: a pessoa
  aplica a sugestão de carga se quiser (botão "Aplicar" no treino, como antes).
- **Derivado.** Nada é gravado: tudo é calculado a partir das sessões finalizadas do perfil ativo, a cada abertura da tela.
  Sem migração e sem mudança no backup (formato 7). Corrigir ou excluir uma sessão muda a estimativa na próxima abertura.
- **Por perfil.** As leituras passam pela unidade de trabalho do perfil ativo (filtro global): um perfil nunca vê os treinos de outro.

## Esforço (RPE e RIR)

`EffortCalculator.RepsInReserve`: repetições em reserva (RIR) registradas; sem RIR, 10 − RPE; série do tipo "até a falha"
sem registro = RIR 0; caso contrário, desconhecido. RPE e RIR são opcionais (ative os campos em Configurações): sem eles,
as regras funcionam com o que há e dizem quando um sinal não pôde ser avaliado.

## Recuperação muscular estimada

Inspirada em recursos de apps como o Fitbod, com regras próprias e documentadas. `MuscleRecoveryCalculator.Estimate`.

| Etapa | Regra |
|---|---|
| Séries que contam | Séries de trabalho concluídas de sessões finalizadas; aquecimento e exercícios de cardio não entram |
| Grupos | 12 grupos (peito, costas, bíceps, tríceps, ombros, trapézio, quadríceps, posteriores, glúteos, panturrilhas, abdômen, antebraços). Cada série soma **1** ao grupo principal e **0,5** a cada secundário. "Corpo inteiro" e "Cardio" não são músculos |
| Esforço | Fator = 1,2 − 0,1 × RIR, entre 0,6 e 1,2 (RIR 0 → 1,2; RIR 2 ou sem registro → 1; RIR 6 ou mais → 0,6) |
| Tamanho | Volume da série (sem carga, repetições; sem repetições, duração) ÷ mediana das séries do mesmo exercício nas últimas 8 semanas, entre 0,75 e 1,25; com menos de 3 séries de referência, 1 |
| Fadiga | Σ séries-equivalentes × e^(−horas desde a sessão ÷ τ), só sessões dos últimos 10 dias |
| τ | 36 h (peito, costas, quadríceps, posteriores, glúteos), 30 h (ombros, trapézio), 24 h (os demais). Meia-vida ≈ τ × ln 2: cerca de 25, 21 e 17 horas |
| Capacidade | Mediana das séries-equivalentes do grupo por sessão, nas sessões em que ele foi o principal (8 semanas, mínimo de 3 sessões; senão 6), entre 4 e 16 |
| Recuperação | 100 × (1 − fadiga ÷ (1,25 × capacidade)), de 0 a 100 |
| Faixas | Baixa abaixo de 50; intermediária de 50 a 79; elevada a partir de 80 |
| Previsão | Horas até a faixa elevada = ⌈τ × ln(fadiga ÷ (0,25 × capacidade))⌉ |

Exemplo: 6 séries de supino com RIR 2, na média do que a pessoa costuma fazer (capacidade 6), sem secundários.
Logo depois: 20%. Com 24 h: 59%. Com 48 h: 79%. Recuperação elevada a partir de 50 h; com 72 h, 89%.

A comparação com a capacidade **da própria pessoa** faz o mesmo treino pesar menos para quem costuma fazer mais séries:
16 séries de peito são muito para quem faz 6 e o habitual para quem faz 16.

Na tela:

- **Mapa corporal** (frente e costas) com a faixa de cada grupo, e a lista "Estimativa por grupo" com o percentual, a faixa,
  quando foi o último treino (direto ou só como secundário) e a previsão para a faixa elevada.
- **Treinados recentemente**: grupos com treino nas últimas 72 horas. **Maior recuperação estimada**: grupos com recuperação
  elevada já treinados nas 8 semanas, fora os das últimas 72 horas (as duas listas nunca repetem um grupo).
- **Distribuição semanal do estímulo**: séries nos últimos 7 dias (diretas + metade das indiretas) por grupo, comparadas com a
  média semanal das 4 semanas anteriores. Só entram na média os blocos de 7 dias que o histórico cobre por inteiro (o primeiro
  treino é de até 1 dia depois do início do bloco); com menos de 2 blocos, não há comparação. "Abaixo do habitual" com 80% da
  média ou menos, "acima do habitual" com 120% ou mais e "perto do habitual" entre os dois.
- **Sugestões para o próximo treino**: as fichas do programa ativo (com exercícios e não arquivadas), da maior para a menor
  recuperação média dos grupos que trabalham, ponderada pelas séries planejadas (secundários com metade do peso; exercícios de
  cardio não entram). A ficha que é a próxima no rodízio do Início aparece marcada; cada uma pode ser iniciada dali, com o
  mesmo fluxo do Início (treino em andamento é retomado ou descartado só com confirmação). Sem programa ativo, a tela cita os
  grupos mais recuperados e os com recuperação baixa.

## Estagnação (platô) por exercício

`PlateauDetectionCalculator.Analyze`, sobre as sessões do exercício nas **últimas 8 semanas**.

- **Nunca com uma sessão só**: são necessárias pelo menos 4 sessões, com 21 dias ou mais entre a primeira e a última, e uma
  sessão nos últimos 21 dias; senão, "Dados insuficientes" (com o que falta). Exercícios de cardio não entram.
- As sessões são divididas em anteriores e recentes (metade cada; com número ímpar, a do meio fica nas anteriores).
- **Métrica principal**: 1RM estimado (Epley, séries até 12 repetições); sem ele, maior carga (no assistido, menor
  assistência é melhor); sem carga, melhor série em repetições ou maior duração. Precisa existir em pelo menos 4 sessões.
- **Classificação** pela melhor marca recente contra a melhor anterior:
  - Em progressão: melhora de 1,5% ou mais, ou mais repetições com a mesma carga (sem queda de 3% ou mais).
  - Queda de desempenho: 3% ou mais abaixo (todas as recentes abaixo da melhor anterior).
  - Possível estagnação: entre os dois.
- **Indicadores mostrados** (o que fundamentou a classificação): métrica principal, maior carga, repetições com a maior carga
  usada nos dois períodos, volume médio por sessão e repetições em reserva (com pelo menos 2 sessões com RPE/RIR em cada
  período; variação de 0,5 ou mais), cada um com os dois valores e a variação. Também a frequência (sessões por semana) e as datas.

A análise aparece na evolução de cada exercício ("Tendência (últimas 8 semanas)") e em lista na tela de recuperação.
Ela nunca muda a ficha nem a carga sugerida; só acrescenta uma observação à sugestão do treino (veja Progressão).

## Semana mais leve (deload)

`DeloadRecommendationCalculator.Evaluate`, sobre as últimas 12 semanas. Precisa de 28 dias de histórico e 6 treinos;
senão, "Ainda sem histórico suficiente". Cinco sinais, cada um mostrado com o valor e o limite:

| Sinal | Presente quando |
|---|---|
| Semanas sem semana mais leve | 8 ou mais semanas completas seguidas com treino, sem nenhuma com menos de 60% das séries da mediana das 4 anteriores (a semana atual não conta) |
| Queda de desempenho | 2 ou mais exercícios em queda, ou, com 3 ou mais analisados, ao menos 1 em queda e metade ou mais entre queda e estagnação |
| Esforço percebido | Média de RIR dos últimos 14 dias pelo menos 1 abaixo da média dos 28 dias anteriores e no máximo 1,5, com 6 séries com RPE/RIR em cada período |
| Volume acumulado | Séries por semana nos últimos 21 dias 20% ou mais acima da média semanal anterior (com pelo menos 4 semanas de base) |
| Recuperação estimada | Metade ou mais dos grupos principais dos treinos dos últimos 14 dias começaram a sessão com recuperação estimada baixa (com pelo menos 4 verificações) |

Classificação: **sugerida** com 3 sinais, ou 2 incluindo a queda de desempenho; **considere** com 2 sinais ou só a queda;
**não indicada** nos demais casos. A tela explica como seria a semana mais leve (menos séries ou carga) e repete que é
opcional: o app não altera fichas nem programas.

## Progressão (dupla progressão aprimorada)

`LoadSuggestionCalculator.Suggest(ProgressionInput)` usa as duas últimas sessões do exercício, RPE/RIR e a tendência:

1. **Aumentar**: todas as séries de trabalho da última sessão chegaram ao topo da faixa → + incremento das configurações
   (no assistido, − assistência), como antes. Com RIR 2 ou mais na última série, o texto acrescenta "com folga (RIR x)".
2. **Reduzir** (novo): todas as séries abaixo do mínimo da faixa **nas duas últimas sessões**, com a mesma carga ou uma
   mais difícil → − incremento (no assistido, + assistência), com o mínimo da faixa como alvo. Uma sessão ruim sozinha nunca
   reduz, e a redução só chega a 0 kg no peso corporal + carga adicional (nos demais, a carga é mantida).
3. **Manter**: nos demais casos. Se todas as séries ficaram com RIR 3 ou mais, o texto sugere mais repetições com a mesma carga.
4. **Observação da tendência**: com possível estagnação ou queda nas últimas 8 semanas, a sugestão ganha uma segunda linha
   que aponta para a análise na evolução do exercício ou para a recuperação muscular.

Sem RPE/RIR, sem sessão anterior e sem tendência, o resultado é idêntico ao da regra anterior (a sobrecarga antiga delega para
a nova, coberta por testes). A sugestão continua só preenchendo as séries quando a pessoa toca em "Aplicar".

## Limitações

- Os grupos secundários vêm do **cadastro atual** do exercício (as sessões guardam o grupo principal no snapshot, mas não os
  secundários): mudar os secundários de um exercício muda a estimativa dos treinos passados.
- Atividades físicas importadas (Health Connect, CSV) e passos não entram na recuperação muscular: só os treinos do GymTrack.
- Os limites (τ, faixas, 1,5%, 3%, 8 semanas…) são escolhas do app, documentadas aqui e testadas; não são valores clínicos.
- Telas do celular compiladas com a validação de bindings (XamlC), mas ainda não abertas num aparelho; as do computador são
  percorridas nos dois temas pelo teste de telas.
