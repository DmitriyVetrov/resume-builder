# P15 (DD-P15-03, DD-P15-28, ADR-057 §1): the API image. Build context: backend/, plus the named context
# `contracts` (the MCP catalogue the Mcp project embeds):
#   docker build --build-context contracts=contracts -f backend/Dockerfile backend
FROM mcr.microsoft.com/dotnet/sdk:10.0.302-noble@sha256:72dd743782f2ae7e5476fd64f6a460045e3998dc862218b80e6944cba79a01b0 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
WORKDIR /src/backend
COPY global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/ src/
COPY --from=contracts mcp/ /src/contracts/mcp/
RUN dotnet restore src/ResumeBuilder.Api/ResumeBuilder.Api.csproj --locked-mode
# linux-x64 only: the native libraries of every other platform are 500 MB the container never loads.
RUN dotnet publish src/ResumeBuilder.Api/ResumeBuilder.Api.csproj -c Release -o /app --no-restore -r linux-x64 --self-contained false -p:UseAppHost=false

# No shell, no package manager; ICU for the CV import's NFKC check (DD-P15-28).
FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble-chiseled-extra@sha256:cae5b962bfb786606def03d250c6a645cc98839095c89e806e4bd8978a68115b
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8080 DOTNET_CLI_TELEMETRY_OPTOUT=1
USER 1654
EXPOSE 8080
ENTRYPOINT ["dotnet", "ResumeBuilder.Api.dll"]
