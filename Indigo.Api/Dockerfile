FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Indigo.sln ./
COPY Indigo.Domain/Indigo.Domain.csproj Indigo.Domain/
COPY Indigo.Application/Indigo.Application.csproj Indigo.Application/
COPY Indigo.Infrastructure/Indigo.Infrastructure.csproj Indigo.Infrastructure/
COPY Indigo.Api/Indigo.Api.csproj Indigo.Api/

RUN dotnet restore Indigo.Api/Indigo.Api.csproj

COPY . .
RUN dotnet publish Indigo.Api/Indigo.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends wget \
    && rm -rf /var/lib/apt/lists/*

ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .

EXPOSE 8080
ENTRYPOINT ["dotnet", "Indigo.Api.dll"]
