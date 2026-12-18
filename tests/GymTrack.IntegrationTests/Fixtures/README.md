# Dados de referência dos testes

## v1.zip — banco e backup da versão 1.0 (antes dos perfis)

Gerado pelo próprio app na versão anterior aos perfis (commit `6def24a`, só com a migração `InitialCreate`),
com o programa de console em [`gerador-v1/`](gerador-v1/Program.cs), que usa os serviços daquela versão e um
relógio fixo (outubro de 2026). Serve aos testes de `ProfileMigrationTests`:

| Arquivo no zip | Conteúdo |
|---|---|
| `data/gymtrack.db3` | Banco real da versão 1.0, após `VACUUM` |
| `media/user/*` | As duas imagens escolhidas pelo usuário (bytes de teste, não são fotos) |
| `backup-v1.zip` | Backup no formato 1 feito no mesmo momento, com o mesmo conteúdo |

O que há no banco, para cobrir todas as regras da migração `AddProfiles`:

- preferências diferentes das padrão (tema claro, libras, descanso de 120 s, RPE e RIR, incremento de 1,25 kg, semana no domingo);
- favoritos, anotações, descanso padrão e um exercício da biblioteca arquivado;
- imagem importada pelo usuário como principal de um exercício da biblioteca e de um personalizado;
- dois personalizados (um usado em fichas e treinos, outro nunca usado);
- programa ativo com duas fichas (uma com nova versão depois de usada) e um programa inativo;
- treinos concluídos, um treino em andamento e recordes;
- dados de exemplo (`IsSample`) carregados pelo botão da época.

### Como gerar de novo

Só é preciso se o banco da versão 1.0 tiver de mudar (o que não deve acontecer: ele representa instalações reais).

1. Extraia o código da versão: `git archive 6def24a | tar -x -C /tmp/gymtrack-v1`.
2. Copie `gerador-v1/Program.cs` e `gerador-v1/fixturegen.csproj.txt` (renomeado para `fixturegen.csproj`)
   para `/tmp/gymtrack-v1/tools/fixturegen/`.
3. `dotnet run --project /tmp/gymtrack-v1/tools/fixturegen -- /tmp/fixture-v1`
4. Compacte o conteúdo de `/tmp/fixture-v1` (pastas `data`, `media` e o `backup-v1.zip`) como `v1.zip`.

O projeto de testes não compila esta pasta (`<Compile Remove="Fixtures\**" />`).
