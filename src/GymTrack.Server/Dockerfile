# Imagem do servidor da sincronização (docs/sincronizacao.md, seção 14). Só o servidor: o app nunca roda em contêiner.
# Construa a partir da raiz do repositório (o .dockerignore de lá deixa entrar só o que o servidor usa):
#   docker build -f src/GymTrack.Server/Dockerfile -t gymtrack-server .
# Nenhum segredo entra na imagem: as conexões chegam por variáveis de ambiente quando o contêiner sobe. Não declare ARG
# com o nome de uma variável do serviço: o Render passa as variáveis como argumentos de build, e um ARG declarado as
# deixaria gravadas nas camadas da imagem.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Primeiro os projetos e as versões dos pacotes: a restauração fica no cache enquanto só o código muda.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/GymTrack.Domain/GymTrack.Domain.csproj src/GymTrack.Domain/
COPY src/GymTrack.Application/GymTrack.Application.csproj src/GymTrack.Application/
COPY src/GymTrack.Server/GymTrack.Server.csproj src/GymTrack.Server/
RUN dotnet restore src/GymTrack.Server/GymTrack.Server.csproj -a $TARGETARCH -p:PublishReadyToRun=true

COPY src/GymTrack.Domain/ src/GymTrack.Domain/
COPY src/GymTrack.Application/ src/GymTrack.Application/
COPY src/GymTrack.Server/ src/GymTrack.Server/
# ReadyToRun: o código já vem compilado para o processador, e a partida gasta menos CPU (o plano grátis do Render tem
# um décimo de CPU, e o primeiro pedido depois de 15 minutos parados acorda o servidor).
RUN dotnet publish src/GymTrack.Server/GymTrack.Server.csproj -c Release -a $TARGETARCH --no-restore \
        -p:PublishReadyToRun=true -p:UseAppHost=false -o /app

# Imagem mínima da Microsoft ("chiseled"): sem shell, sem gerenciador de pacotes e sem root. O servidor usa
# InvariantGlobalization e não precisa de ICU nem de fusos horários.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
# O Render manda os pedidos para a porta do PORT dele, 10000 por padrão. Mudou o PORT lá? Mude aqui também.
ENV ASPNETCORE_HTTP_PORTS=10000
EXPOSE 10000
USER $APP_UID
ENTRYPOINT ["dotnet", "GymTrack.Server.dll"]
