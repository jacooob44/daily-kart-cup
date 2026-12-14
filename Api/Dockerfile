# Builds the API into a small container image, for hosting on Render (see render.yaml), Fly.io, Azure, etc.
# Listens on port 8080, or on $PORT if the host sets one.
# Run from the repository root:  docker build -f Api/Dockerfile -t daily-kart-cup-api .
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Shared/ Shared/
COPY Game/Assets/Scripts/Shared/ Game/Assets/Scripts/Shared/
COPY Web/ Web/
COPY Api/ Api/
RUN dotnet publish Api/DailyKartCup.Api/DailyKartCup.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "DailyKartCup.Api.dll"]
