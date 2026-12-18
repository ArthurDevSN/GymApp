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

## Versão 1.3 — versão para computador (Windows, macOS e Linux)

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

Adiados para as próximas etapas: peso inicial no perfil (etapa 2, com o histórico de peso) e criptografia opcional do backup com
senha (antes da etapa 4).

## Próximas etapas da evolução (plano aprovado)

Cada etapa termina com os três projetos de teste passando e uma versão utilizável. Depois da etapa 1, as etapas 2, 3 e 6 podem
andar em paralelo.

| Etapa | Entrega | Depende de |
|---|---|---|
| 2 — Corpo e peso | Histórico de peso e medidas, Evolução › Corpo, CSV de peso | 1 |
| 3 — Passos manuais e por arquivo | Passos por dia, semana e mês, médias, importação CSV, cartão Hoje | 1; D15 |
| 4 — Health Connect | Leitura de passos, peso e treinos no Android (prova técnica do binding antes), política de privacidade | 3; D6, D7, D12, D13, D16 |
| 5 — HealthKit | Leitura no iPhone (exige Mac, iPhone e conta Apple) | 4 |
| 6 — Alimentação | Diário alimentar offline com a TACO e alimentos próprios | 1; D9 |
| 7 — Energia e balanço | Gasto basal estimado + calorias ativas, sem dupla contagem, sempre marcado como estimativa | 2, 3 e 6; D14 |
| 8 — Atividades importadas | Treinos do Health Connect e do HealthKit, sobreposições, arquivo do app Saúde | 4 ou 5, e 7 |
| 9 — Samsung Health Data SDK (condicional) | Só com parceria aprovada e necessidade não coberta pelo Health Connect | D8 |

## Próximos passos recomendados

1. **Testar em um celular real** (Android 10+). A interface foi conferida em emulador Android 12 com CPU emulada por software
   (lento, mas fiel ao layout); desempenho e cronômetro com tela bloqueada devem ser validados no aparelho.
2. **Chave de assinatura própria** antes de usar o app no dia a dia (atualizações exigem a mesma chave — ver README).
3. **Imagens reais dos exercícios** com licença verificável (domínio público, CC0/CC BY com atribuição real ou fotos próprias):
   arquivos em `Resources/Raw/media/bundled/exercises/` + entradas em `Seed/media-manifest.json` (incrementar `version`).
4. **Acessibilidade**: revisão completa com TalkBack (descrições em todos os botões de ícone, títulos de seção, resumo textual dos gráficos).
5. **Peso corporal do usuário** (etapa 2, tabela própria com histórico por perfil): permite volume e 1RM corretos em exercícios
   com peso corporal, peso corporal + carga e assistidos.
6. **Exportar/importar uma ficha isolada** (JSON) para compartilhar treinos.
7. Supersets/bi-sets (agrupamento de exercícios na ficha e na execução) e "repetir uma sessão anterior" como treino livre.
8. **iOS**: gerar e testar em um Mac/iPhone (fluxo completo de treino, cronômetro com tela bloqueada, backup pelo app Arquivos);
   depois, Live Activities para mostrar a contagem regressiva na tela de bloqueio (extensão em Swift) e layout para iPad.
9. **Modelo compilado do EF Core** (`dotnet ef dbcontext optimize --precompile-queries`) antes de migrar para o .NET 11,
   quando o iOS passa a usar o runtime CoreCLR e o interpretador Mono deixa de existir.
10. **Computador**: abrir os pacotes em um Windows e em um Mac reais; se for distribuir para outras pessoas, assinatura de
    código (certificado no Windows; Developer ID + notarização no macOS) e instaladores (MSIX/Inno Setup, `.dmg`, Flatpak/AppImage).
11. **Computador**: notificação nativa do Windows (hoje o aviso em segundo plano é som + destaque na barra de tarefas) e
    arrastar-e-soltar para reordenar exercícios da ficha (hoje por setas).

## Funcionalidades futuras (arquitetura preparada, não implementadas)

| Funcionalidade | Como a arquitetura ajuda |
|---|---|
| Android Health Connect | Sessões com início/fim/duração/volume prontos para exportar como "exercise sessions"; exigirá permissões próprias |
| Smartwatch (Wear OS) | Cronômetro baseado em horário de término (UTC) e casos de uso independentes da UI |
| Sincronização em nuvem / Google Drive | GUID v7 em todas as entidades, `CreatedAt/UpdatedAt`, backup completo em JSON versionado |
| Backend ASP.NET Core + autenticação | Repositórios e `IUnitOfWorkFactory` isolam o EF Core; DTOs da camada Application reutilizáveis |
| Medidas corporais, % de gordura, fotos de evolução | Novas tabelas pessoais (`IProfileOwned`) + migrações; mídia local já tem armazenamento e backup |
| Desbloqueio por biometria, backup e mescla de um único perfil | Perfis com PIN e backup formato 2 já separam os dados por `ProfileId` |
| IA para análise de desempenho | Séries planas (`SetRecord`) e métricas por tipo de exercício já calculadas no domínio |
| Versão web | Domain/Application são bibliotecas .NET puras, sem dependência de MAUI |
| ~~Versão Windows / Mac~~ | Entregue na 1.3 como app Avalonia (Windows, macOS e Linux) — ver "Versão para computador" no README |
| GIFs e vídeos demonstrativos | `ExerciseMedia.MediaType` já prevê `Gif` e `Video` |

## Limitações conhecidas

- O PIN protege as telas do perfil, não o arquivo do banco: quem tem acesso à pasta de dados (ou a um backup) lê os dados
  sem o PIN. O backup ainda não é criptografado.
- Restaurar um backup substitui **todos** os perfis do destino; ainda não é possível restaurar ou mesclar um único perfil.
- As colunas antigas de preferências e da camada pessoal dos exercícios continuam no banco, sem uso, até uma migração de
  limpeza aprovada à parte.

Da 1.0.0:

- Sete exercícios ainda usam **placeholders identificados** (sem imagem livre verificável que mostre exatamente o movimento);
  os outros 94 têm ilustrações com licença livre (créditos em `docs/licenses/imagens-exercicios.md`).
- APK assinado com a chave de depuração do SDK.
- Exercícios com peso corporal não somam o peso do usuário ao volume (ainda não registrado).
- Alguns fabricantes encerram serviços em segundo plano de forma agressiva; se o aviso de fim do descanso atrasar com a tela bloqueada,
  desative a otimização de bateria para o GymTrack.
- Android (API 29+, arm64 e x86_64) testado em emulador; iOS (15+, somente iPhone) implementado, mas ainda não executado.
- No iOS: sem contagem regressiva na tela de bloqueio (apenas o aviso no fim do descanso); som e vibração da notificação seguem
  os ajustes do sistema, e vibração sem som só acontece com o app aberto.
