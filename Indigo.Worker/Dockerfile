FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Indigo.sln ./
COPY Indigo.Domain/Indigo.Domain.csproj Indigo.Domain/
COPY Indigo.Application/Indigo.Application.csproj Indigo.Application/
COPY Indigo.Infrastructure/Indigo.Infrastructure.csproj Indigo.Infrastructure/
COPY Indigo.Worker/Indigo.Worker.csproj Indigo.Worker/

RUN dotnet restore Indigo.Worker/Indigo.Worker.csproj

COPY . .
RUN dotnet publish Indigo.Worker/Indigo.Worker.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "Indigo.Worker.dll"]
