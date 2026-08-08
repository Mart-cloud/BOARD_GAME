FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/BoardGame.Common/BoardGame.Common.csproj src/BoardGame.Common/
COPY src/BoardGame.Games.Uno/BoardGame.Games.Uno.csproj src/BoardGame.Games.Uno/
COPY src/BoardGame.Games.WhoIsBullKing/BoardGame.Games.WhoIsBullKing.csproj src/BoardGame.Games.WhoIsBullKing/
COPY src/BoardGame.Server/BoardGame.Server.csproj src/BoardGame.Server/
RUN dotnet restore src/BoardGame.Server/BoardGame.Server.csproj

COPY src/BoardGame.Common/ src/BoardGame.Common/
COPY src/BoardGame.Games.Uno/ src/BoardGame.Games.Uno/
COPY src/BoardGame.Games.WhoIsBullKing/ src/BoardGame.Games.WhoIsBullKing/
COPY src/BoardGame.Server/ src/BoardGame.Server/
RUN dotnet publish src/BoardGame.Server/BoardGame.Server.csproj \
    --configuration Release \
    --output /app/publish \
    --no-restore \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

COPY --from=build --chown=app:app /app/publish/ ./
RUN mkdir -p /app/data && chown app:app /app/data

USER app
ENV ASPNETCORE_URLS=http://0.0.0.0:5080
EXPOSE 5080

ENTRYPOINT ["dotnet", "BoardGame.Server.dll"]
