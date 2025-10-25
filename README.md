# Url Shortener

API minimalista em .NET 9 que encurta URLs e gerencia redirecionamentos com cache inteligente e contagem de cliques.

## Principais recursos
- Encurtamento determinístico com Base62 e normalização de URLs.
- Cache Redis com stale-while-revalidate e single-flight; flush assíncrono de cliques para PostgreSQL.
- Autenticação via JWT (Keycloak) no endpoint de criação; redirecionamento público.
- Observabilidade com OpenTelemetry (OTLP) e logging estruturado Serilog + Elasticsearch.
- Swagger disponível em ambiente de desenvolvimento.

## Stack
- ASP.NET Core Minimal APIs
- Entity Framework Core + PostgreSQL
- Redis (cache e contador de cliques)
- Serilog e OpenTelemetry
- Keycloak (OAuth2/JWT)

## Como rodar
1. Pré-requisitos: .NET SDK 9, PostgreSQL, Redis. (Opcional: Jaeger/OTLP collector, Elasticsearch, Keycloak).
2. Configure variáveis de ambiente ou `appsettings.*`:
   - `ConnectionStrings__Default` – string de conexão PostgreSQL.
   - `Redis` – endpoint Redis (ex.: `localhost:6379`).
   - `ShortDomain` – domínio exibido nas respostas (ex.: `https://sho.rt`).
   - `Keycloak__Authority` – emissor dos tokens JWT.
   - `Elastic__Url`, `Elastic__IngestPipeline` (opcional).
3. Execute a API: `dotnet run --project UrlShortener.Core`.

Swagger UI: `https://localhost:5001/swagger` (modo Development).

## Endpoints
- `POST /api/v1/data/shorten` (auth) – cria URL curta.
- `GET /api/v1/shortUrl/{hash}` – redireciona para o destino original.
- `GET /healthz` – verificação de saúde.

## Objetivos

- Exibir e aperfeiçoar meu conhecimento em Systems Design, Escalabilidade, Availabilidade, Reliabiliade, Segurança, Tracing Distribuído, Caching Inteligente, entre outras coisas...