# Recursos avançados do treino (GymTrack 2.0, fase 6)

Grupos de exercícios (bi-set, superset e afins), troca de exercício só no treino, calculadoras de aquecimento e de anilhas e
periodização em ciclos. Tudo funciona sem internet, fica no perfil em uso e entra no backup. Nenhum desses recursos altera
fichas, programas ou cargas por conta própria.

Código: `Domain/Services/ExerciseGrouping.cs`, `Domain/Services/Substitution.cs`, `Domain/Services/LoadingTools.cs`,
`Domain/Services/Periodization.cs`, `Domain/Entities/TrainingCycle.cs`, `Application/Services/SessionService.cs`,
`Application/Services/CycleService.cs`, `Application/Models/LoadingSettings.cs` e os textos em
`Application/Text/AdvancedTrainingText.cs`. Testes: `tests/GymTrack.UnitTests/AdvancedTrainingTests.cs` e
`tests/GymTrack.IntegrationTests/AdvancedTrainingTests.cs`.

## 1. Grupos: bi-set, superset, tri-set, série gigante e circuito

### Como é guardado

Uma coluna, `GroupNumber`, no exercício da ficha (`WorkoutTemplateExercises`) e no snapshot do treino
(`WorkoutSessionExercises`). Exercícios **vizinhos** com o mesmo número formam um grupo; `NULL` é exercício solto.
Ao salvar, o número é normalizado (`ExerciseGrouping.Normalize`): os grupos ficam numerados 1, 2, 3… na ordem da lista
e um número que sobrou sozinho vira `NULL`. Não há tabela de grupos: reordenar a lista já reorganiza os grupos.

### Nome e tipo

Os grupos recebem letras na ordem da lista (A, B, C… depois de Z, AA, AB…) e cada exercício um código: A1, A2, B1…
O tipo não é escolhido: vem do tamanho do grupo e do grupo muscular principal de cada exercício.

| Exercícios | Mesmo grupo muscular | Grupos musculares diferentes |
|---|---|---|
| 2 | Bi-set | Superset |
| 3 | Tri-set | Circuito |
| 4 ou mais | Série gigante | Circuito |

### Descanso da rodada

Num grupo, faz-se uma série de cada exercício em sequência, sem descanso entre eles, e o descanso vem no fim da
**rodada**. Por isso o grupo tem um descanso só: o do último exercício. Ao salvar a ficha, todos os membros recebem
esse valor; o editor mostra o campo só no último ("Descanso da rodada") e, nos outros, "Sem descanso: siga para A2".
Juntar dois exercícios (na ficha ou no treino) usa o maior descanso entre os do novo grupo; alterar o descanso de um
membro durante o treino vale para o grupo todo.

### Durante o treino

Depois de cada série concluída, `GroupSequence.After` decide o próximo passo:

1. Se outro exercício do grupo, depois deste, tem série pendente do mesmo tipo (aquecimento ou trabalho), a rodada
   continua nele: o cronômetro não começa e o app avisa "Agora: A2 · Crucifixo com halteres".
2. Senão, a rodada acabou: começa o descanso da rodada, com o próximo passo no aviso ("Próxima rodada: A1 · Supino reto
   com barra — série 2"). As rodadas de aquecimento vêm antes das de trabalho.
3. Quando todos os exercícios do grupo terminam, o aviso é "Bi-set A concluído" (ou o tipo do grupo).

Exercícios com menos séries saem das rodadas seguintes, e a sequência continua mesmo quando a pessoa conclui séries
fora da ordem. Cada série continua registrada individualmente, com carga, repetições, RPE/RIR e recordes, como antes.

Exemplo — bi-set A (supino 3 séries, crucifixo 3 séries, descanso da rodada 90 s):
supino 1 → crucifixo 1 → descanso 90 s → supino 2 → crucifixo 2 → descanso 90 s → supino 3 → crucifixo 3 → descanso 90 s.

### Editar

- **Na ficha** (menu do exercício › "Agrupar com o próximo", "Agrupar com o anterior" ou "Separar do grupo"). As setas
  movem dentro do grupo trocando com o vizinho; na ponta do grupo, o grupo inteiro anda; um exercício solto passa pelo
  grupo inteiro. Arrastar um exercício para o meio de um grupo o coloca no grupo. Separar o primeiro ou o último deixa o
  exercício onde está, solto; separar um do meio o coloca logo depois do grupo. Juntar, separar ou mover um grupo é
  mudança de **estrutura**: numa ficha já usada, cria nova versão (`TemplateVersioningPolicy`); a versão usada não muda.
- **No treino** (menu do exercício › "Agrupar com o próximo" ou "Separar do grupo", e as setas "Mover para cima/baixo"):
  mudam só a sessão em andamento; a ficha não muda. Remover um exercício de um grupo de dois desfaz o grupo.

### Duração estimada da ficha

No grupo, o descanso conta uma vez por rodada; o número de rodadas é o do exercício com mais séries. Exemplo: dois
exercícios de 3 séries com 90 s — soltos, 6 descansos; em bi-set, 3 descansos.

### Histórico, CSV e exemplo

O detalhe de um treino mostra o código e o tipo do grupo ("A1 · Bi-set") lidos do snapshot da sessão: mudar a ficha
depois não muda o histórico. O CSV do histórico tem a coluna `Grupo` ("A1 (Bi-set)"; vazio no exercício solto).
Os dados de exemplo têm um bi-set de tríceps no Treino A e um superset de quadríceps e posteriores no Treino C.

## 2. Troca de exercício só no treino

Menu do exercício no treino › **Trocar exercício (só neste treino)**. Serve para quando o aparelho está ocupado, falta
um equipamento ou o exercício incomoda naquele dia.

### Sugestões

Entram exercícios do **mesmo grupo muscular principal** do exercício planejado, sem os arquivados e sem os que já
estão no treino; as 10 com mais pontos aparecem primeiro (`SubstitutionRanker`). Pontos:

| Critério | Pontos |
|---|---|
| Músculo secundário em comum | 2 cada (até 3 músculos) |
| Mesmo equipamento | 4 |
| Mesmo tipo de registro | 3 |
| Tipo diferente, os dois com repetições | 1 |
| Duração no lugar de repetições, ou o contrário | −5 |
| Mesma lateralidade (unilateral ou bilateral) | 2 |
| Favorito do perfil | 2 |
| Já feito pelo perfil (treinos finalizados) | 1; 5 treinos ou mais, 2 |
| Já usado no lugar deste exercício | 4 + 1 por vez (até 8) |

Empate: o mais usado no lugar deste exercício, depois o mais feito, depois o nome. Cada sugestão mostra o porquê
("Mesmo grupo muscular · músculos secundários em comum · mesmo equipamento · usado 2 vezes no lugar deste"). A busca
("Buscar outro exercício pelo nome", sem acentos, em português ou inglês) encontra qualquer exercício não arquivado da
biblioteca e os personalizados do perfil, menos os que já estão no treino.

### O que muda

- **Antes de qualquer série concluída**: o exercício é trocado no mesmo lugar do treino, com o mesmo número de séries.
- **Depois de séries concluídas**: as séries feitas ficam no exercício original; as que faltam passam para o novo,
  inserido logo depois dele. O app explica antes de confirmar ("A série concluída fica no exercício atual; as 2 séries
  que faltam passam para o novo exercício.").
- **Todas as séries já concluídas**: não há troca; para fazer outro exercício, adicione-o ao treino.

O snapshot do item passa a ser o do exercício **executado** (nome, grupo muscular, equipamento, tipo, imagem), e o
exercício planejado fica registrado em `ReplacedExerciseId`/`ReplacedExerciseName` ("No lugar de Supino reto com barra"
no treino e no histórico; coluna `No lugar de` no CSV). A carga sugerida da ficha não é levada para o substituto (era de
outro exercício); a sugestão de carga do substituto vem do histórico dele. Recordes, tendência, recuperação estimada e
gráficos ficam com o exercício executado.

A ficha **nunca** muda. Na tela de troca, o cartão "Planejado na ficha" desfaz a troca (enquanto o exercício planejado
não está no treino); a marca "No lugar de" sai. Não é possível trocar por um exercício que já está no treino ou arquivado, nem trocar num treino finalizado.

Um exercício personalizado citado só como "planejado" de uma troca continua referenciado: excluí-lo o arquiva, para que
o histórico continue legível.

## 3. Calculadora de aquecimento

Menu do exercício no treino › **Aquecimento e anilhas** (com a carga do exercício; a barra vem ligada para barra, barra W e
Smith), ou Configurações › Treino › Aquecimento e anilhas (para consultar e configurar).

### Entradas e configuração pessoal

- **Carga de trabalho**: a da próxima série de trabalho do exercício (ou a carga sugerida); pode ser alterada na tela.
- **Etapas** (percentual da carga e repetições): padrão 40% × 8, 60% × 5 e 80% × 3. De 1 a 8 etapas, de 10% a 95%,
  em ordem crescente, de 1 a 30 repetições.
- **Descanso entre as séries de aquecimento**: padrão o mesmo do exercício; pode ser de 0 a 30 min.
- **Barra**: com a barra, as cargas são arredondadas para o que dá para montar com as anilhas disponíveis e nunca ficam
  abaixo da barra vazia; sem a barra (halteres, máquinas), para o incremento de carga do perfil.

A configuração é do perfil (`ProfileSettings.WarmupScheme` e `WarmupRestSeconds`), guardada só quando difere do padrão
("Restaurar padrões" volta a ela). Um perfil novo começa com a do perfil que o criou.

### Cálculo

Cada etapa = percentual × carga de trabalho, arredondado. Ficam de fora as etapas sem carga, as que chegariam à carga de
trabalho e as que repetiriam a carga da anterior.

- 100 kg na barra de 20 kg, anilhas padrão: 40 kg × 8, 60 kg × 5, 80 kg × 3.
- 32 kg em halteres, incremento de 2,5 kg: 12,5 kg × 8, 20 kg × 5, 25 kg × 3.
- 30 kg na barra de 20 kg: 40% e 60% ficariam abaixo da barra (20 kg × 8, depois 20 kg de novo, que sai) e 80% dá
  25 kg: 20 kg × 8 e 25 kg × 3.

### Aplicar ao treino

"Aplicar ao treino" troca as séries de aquecimento daquele exercício pelas calculadas, antes das séries de trabalho
(até 8 séries). Só antes da primeira série concluída do exercício; a ficha não muda. Aplicar de novo substitui o
aquecimento anterior, sem somar. Depois de uma série de aquecimento, o cronômetro usa o descanso do aquecimento.

## 4. Calculadora de anilhas

Mesma tela do aquecimento.

### Configuração pessoal

- **Peso da barra**: padrão 20 kg (45 lb na unidade lb, convertido); de 0 a 100 kg.
- **Anilhas disponíveis**: padrão 25, 20, 15, 10, 5, 2,5 e 1,25 kg (45, 35, 25, 10, 5 e 2,5 lb na unidade lb); até
  15 tamanhos, de 0,1 a 100 kg. Toque nos pesos para ligar ou desligar e em "+ Outro peso" para incluir outro.

Os valores são gravados em kg (`BarWeightKg`, `AvailablePlatesKg`) e mostrados na unidade do perfil.

### Cálculo

Carga de cada lado = (carga desejada − barra) ÷ 2. Entre as combinações com o menor número de anilhas, vale a que usa as
mais pesadas primeiro (`PlateCalculator`, em centésimos, sem erro de arredondamento).

- **100 kg** na barra de 20 kg: 40 kg de cada lado = **25 + 15 kg**.
- 140 kg com anilhas de 20, 10 e 5 kg: 60 kg de cada lado = 3 × 20 kg.
- 225 lb na barra de 45 lb: 90 lb de cada lado = 2 × 45 lb.
- **Sem combinação exata**: mostra as cargas possíveis mais próximas abaixo e acima. Ex.: 101 kg com as anilhas padrão
  → 100 kg (25 + 15) ou 102,5 kg (25 + 15 + 1,25).
- Carga menor que a barra: avisa quanto pesa a barra sozinha.

O desenho mostra a barra com as anilhas de um lado, espelhadas do outro, com altura e cor pelo tamanho da anilha.
A calculadora considera quantas anilhas de cada peso forem necessárias: confira se há pares suficientes na academia.

## 5. Periodização (ciclos)

Meus treinos › cartão **Periodização** › lista de ciclos (em andamento, planejados e o histórico de ciclos).

### Ciclo e fases

Um ciclo tem nome, data de início, observações e de 1 a 12 **fases** seguidas, cada uma com tipo, semanas (1 a 26),
programa associado opcional e observações. O ciclo inteiro tem até 104 semanas. Tipos de fase:

| Fase | Descrição na tela (orientação geral, não prescrição) |
|---|---|
| Adaptação | Cargas moderadas para aprender ou retomar os movimentos. |
| Hipertrofia | Volume moderado a alto, em geral de 6 a 12 repetições. |
| Força | Cargas altas e menos repetições, com descansos mais longos. |
| Intensificação | Intensidade maior e volume menor, perto das cargas máximas. |
| Recuperação | Treinos mais leves entre blocos mais intensos. |
| Deload | Redução planejada de volume ou carga, em geral por uma semana. |

A estrutura é deliberadamente simples: não há prescrição por semana, progressão automática nem troca automática de
programa.

### Datas e situação

As fases começam uma depois da outra a partir do início; o fim planejado é início + 7 × semanas − 1 (`CyclePlanner`).
Exemplo: início em 05/01/2026 (segunda-feira) com adaptação 2, hipertrofia 6, força 3 e deload 1 semana → adaptação de
05/01 a 18/01, hipertrofia de 19/01 a 01/03, força de 02/03 a 22/03, deload de 23/03 a 29/03; fim em 29/03/2026.

A situação é calculada no dia: **planejado** (antes do início), **em andamento** ("Semana 3 de 12 · Hipertrofia (semana 1
de 6)"), **concluído** (depois do fim) ou **encerrado antes do fim**. Nada disso é gravado.

- **Sem sobreposição**: no mesmo perfil, dois ciclos não podem ter dias em comum (ao criar, alterar e retomar).
- **Encerrar ciclo hoje** (com confirmação): o ciclo termina hoje e as semanas seguintes ficam livres para outro ciclo.
- **Retomar**: o ciclo volta a seguir o plano, se as semanas não estiverem em outro ciclo.
- **Excluir** (com confirmação): apaga o ciclo e as fases; programas e treinos não mudam.

### Programas

Associar um programa a uma fase **não o ativa**. Na fase cujo programa está inativo, o detalhe do ciclo oferece "Ativar
este programa" (com confirmação, pelo mesmo caminho de Meus treinos, que desativa o atual); tocar no programa abre a
tela dele. Um programa apagado deixa
a fase sem programa; um arquivado continua aparecendo como "(arquivado)".

### Calendário e histórico

O detalhe do ciclo mostra as fases (período, descrição, programa, observações e treinos feitos) e o **calendário por
semana**: cada semana com as datas, a cor da fase, a marca da semana atual e o número de treinos finalizados naquela
semana (contados pelas datas das sessões, sem ligar sessões ao ciclo). Semanas depois de um encerramento ficam
esmaecidas. A lista guarda os ciclos concluídos e encerrados como histórico; a faixa colorida de cada cartão mostra as
fases e a posição de hoje. Cores das fases: `Palette.Phase` (adaptação `Info`, hipertrofia `ChartAccent`, força `Danger`,
intensificação `Warning`, recuperação `Success`, deload `TextTertiary`).

Os dados de exemplo têm o ciclo "Exemplo — Ciclo de 12 semanas" (adaptação 2, hipertrofia 6, força 3, deload 1), em
andamento, com o programa de exemplo nas fases de treino.

## 6. Dados e backup

- Migração `AddAdvancedTraining`: colunas anuláveis (`GroupNumber`, `ReplacedExerciseId`, `ReplacedExerciseName`, e as
  quatro das calculadoras em `ProfileSettings`) e as tabelas `TrainingCycles` e `TrainingCyclePhases`. Nada é recriado e
  nenhum dado existente muda. Detalhes em [DATABASE.md](../DATABASE.md).
- Backup formato 8: leva ciclos e fases; grupos, trocas e configuração vão nas linhas de fichas, sessões e preferências.
  Backups do formato 7 ou anteriores restauram sem esses dados. A restauração recusa grupos, trocas, configurações e
  ciclos fora das regras acima.
- Exclusão de perfil apaga os ciclos e as fases do perfil.

## 7. Limitações conhecidas

- A calculadora de anilhas não sabe quantos pares de cada peso existem: considera quantos forem necessários (o aviso
  na tela diz isso).
- Os grupos não guardam um tipo escolhido pela pessoa: o nome (bi-set, superset…) vem do tamanho e dos músculos.
- A troca de exercício não muda a ficha; para mudar de vez, edite a ficha (o que cria uma nova versão se ela já foi usada).
- O ciclo não troca de programa sozinho quando uma fase começa: a pessoa ativa o programa quando quiser.
