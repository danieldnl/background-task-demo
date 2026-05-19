# Background Task Demo — Guia Didático

**Stack:** Angular 19 · .NET 10 Minimal APIs · SignalR · SQLite · Serilog  
**Objetivo:** Demonstrar como executar processos longos em background sem bloquear o usuário, com duas estratégias diferentes de comunicação de progresso: **Polling HTTP** e **WebSockets via SignalR**.

---

## Índice

1. [O Problema](#1-o-problema)
2. [Arquitetura Geral](#2-arquitetura-geral)
3. [Backend: .NET 10 com Minimal APIs](#3-backend-net-10-com-minimal-apis)
4. [Fila de Background: Channel\<T\> + BackgroundService](#4-fila-de-background-channelt--backgroundservice)
5. [Persistência: SQLite com Dapper](#5-persistência-sqlite-com-dapper)
6. [Logging: Serilog com Rolling Files](#6-logging-serilog-com-rolling-files)
7. [Comunicação: Polling HTTP (Tela 1)](#7-comunicação-polling-http-tela-1)
8. [Comunicação: WebSockets com SignalR (Tela 2)](#8-comunicação-websockets-com-signalr-tela-2)
9. [Comparativo: Polling × SignalR × SSE](#9-comparativo-polling--signalr--sse)
10. [Frontend: Angular 19](#10-frontend-angular-19)
11. [Como Rodar o Projeto](#11-como-rodar-o-projeto)
12. [Exercícios para Aprendizado](#12-exercícios-para-aprendizado)

---

## 1. O Problema

Em aplicações reais, alguns processos demoram segundos, minutos ou até horas:

- Geração de relatórios PDF
- Importação/exportação de arquivos grandes (Excel, XML)
- Envio de e-mails em massa
- Processamento de imagens ou vídeos
- Chamadas para APIs externas lentas
- Jobs de ETL (Extract, Transform, Load)

### Abordagem ingênua (errada) ❌

```
Browser ─── POST /api/processar ──────────────────────────────────────► Servidor
Browser ◄──────────────── (aguarda 60s bloqueado) ◄──────────────────── Servidor
```

Problemas:
- O browser "trava" esperando a resposta
- Após ~30s, proxies e firewalls podem encerrar a conexão (timeout)
- O usuário não vê nenhum progresso
- Se fechar o browser, o processo é interrompido

### Abordagem correta (este projeto) ✅

```
Browser ─── POST /api/jobs ─► Servidor: cria job, enfileira, responde { id } imediatamente
Browser ◄── 201 { id } ─────► (< 50ms)

Background:  Servidor processa em paralelo, atualiza SQLite a cada etapa

Tela 1 (Polling): Browser pergunta GET /api/jobs a cada 2s e mostra o progresso
Tela 2 (SignalR): Servidor empurra progresso ao browser via WebSocket em tempo real
```

---

## 2. Arquitetura Geral

```
┌─────────────────────────────────────────────────────────────────┐
│                        Angular 19 (port 4200)                   │
│                                                                  │
│  ┌─────────────────────┐    ┌────────────────────────────────┐  │
│  │  Tela 1 — Polling   │    │   Tela 2 — SignalR             │  │
│  │                     │    │                                │  │
│  │  GET /api/jobs      │    │  WS /hubs/progress             │  │
│  │  a cada 2 segundos  │    │  recebe "ProgressUpdated"      │  │
│  │  (interval+switchMap│    │  (HubConnectionBuilder)        │  │
│  └──────────┬──────────┘    └──────────────┬─────────────────┘  │
│             │ HTTP REST                     │ WebSocket          │
└─────────────┼─────────────────────────────┼────────────────────┘
              │                             │
              ▼                             ▼
┌─────────────────────────────────────────────────────────────────┐
│                    .NET 10 WebAPI (port 5000)                   │
│                                                                  │
│  ┌──────────────────┐   ┌────────────────────────────────────┐  │
│  │  Minimal APIs    │   │  SignalR Hub (/hubs/progress)      │  │
│  │                  │   │                                    │  │
│  │  POST /api/jobs  │   │  ProgressHub : Hub                 │  │
│  │  GET  /api/jobs  │   │  (só recebe conexões)              │  │
│  │  GET  /api/jobs/ │   │                                    │  │
│  │       {id}       │   └────────────────────────────────────┘  │
│  └────────┬─────────┘                  ▲                        │
│           │                            │ IHubContext<ProgressHub>│
│           │ EnqueueAsync(jobId)         │                        │
│           ▼                            │                        │
│  ┌──────────────────┐   ┌─────────────┴──────────────────────┐  │
│  │ BackgroundTask   │   │  JobProcessorService               │  │
│  │ Queue            │──►│  (BackgroundService)               │  │
│  │ Channel<Guid>    │   │                                    │  │
│  │ (Singleton)      │   │  ┌ Loop: DequeueAsync()            │  │
│  └──────────────────┘   │  ├ ProcessJobAsync() (fire&forget) │  │
│                         │  ├ Task.Delay(1500ms) × 20 etapas  │  │
│                         │  ├ SaveChangesAsync() → SQLite      │  │
│                         │  └ SendAsync("ProgressUpdated")     │  │
│                         └────────────────────────────────────┘  │
│                                        │                        │
│                                        ▼                        │
│                         ┌──────────────────────────────────────┐ │
│                         │  SQLite (jobs.db)                    │ │
│                         │  Tabela: JobExecutions               │ │
│                         │  Id | Status | Progress | Message    │ │
│                         └──────────────────────────────────────┘ │
│                                                                  │
│                         ┌──────────────────────────────────────┐ │
│                         │  Serilog → logs/app-YYYYMMDD.txt     │ │
│                         └──────────────────────────────────────┘ │
└─────────────────────────────────────────────────────────────────┘
```

---

## 3. Backend: .NET 10 com Minimal APIs

### O que são Minimal APIs?

Introduzidas no .NET 6, as **Minimal APIs** permitem definir endpoints HTTP diretamente no `Program.cs` (ou em classes auxiliares) sem necessidade de Controllers, Attributes de rota ou herança.

```csharp
// Controller tradicional (muito boilerplate)
[ApiController]
[Route("[controller]")]
public class JobsController : ControllerBase {
    [HttpPost] public async Task<IActionResult> Create() { ... }
}

// Minimal API (direto ao ponto)
app.MapPost("/api/jobs", async (IBackgroundTaskQueue queue, IDbConnectionFactory db) => {
    var job = new JobExecution();
    await db.CreateConnection().ExecuteAsync("INSERT INTO JobExecutions ...", job);
    await queue.EnqueueAsync(job.Id);
    return Results.Created($"/api/jobs/{job.Id}", new { id = job.Id });
});
```

### Organização dos endpoints

Para não poluir o `Program.cs`, os endpoints foram extraídos para `Endpoints/JobEndpoints.cs` como um **extension method**:

```csharp
// JobEndpoints.cs
public static class JobEndpoints
{
    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/jobs").WithTags("Jobs");
        group.MapPost("/", ...);
        group.MapGet("/", ...);
        group.MapGet("/{id:guid}", ...);
        return app;
    }
}

// Program.cs — uso limpo
app.MapJobEndpoints();
```

### Endpoints criados

| Método | Rota | Comportamento |
|--------|------|---------------|
| `POST` | `/api/jobs` | Cria job no SQLite, enfileira no Channel, retorna `{ id }` **imediatamente** |
| `GET` | `/api/jobs` | Lista todos os jobs ordenados por `StartedAt` desc |
| `GET` | `/api/jobs/{id}` | Retorna progresso de um job específico |

---

## 4. Fila de Background: Channel\<T\> + BackgroundService

### Por que usar uma fila?

Quando o endpoint `POST /api/jobs` recebe uma requisição, ele NÃO deve executar o processamento diretamente — isso bloquearia o response. Em vez disso, ele **publica uma mensagem** na fila e retorna imediatamente.

### System.Threading.Channels

`Channel<T>` é a solução **nativa do .NET** para o padrão produtor-consumidor assíncrono. É thread-safe, eficiente e não requer bibliotecas externas.

```csharp
// Criação: fila limitada (backpressure)
var channel = Channel.CreateBounded<Guid>(new BoundedChannelOptions(100) {
    FullMode = BoundedChannelFullMode.Wait  // produtor aguarda se a fila encher
});

// Produtor (endpoint HTTP)
await channel.Writer.WriteAsync(jobId);   // não bloqueia

// Consumidor (BackgroundService)
var jobId = await channel.Reader.ReadAsync(stoppingToken); // aguarda próximo item
```

### BackgroundService

`BackgroundService` é a classe base do .NET para serviços de longa duração que rodam em background com o host da aplicação:

```csharp
public class JobProcessorService : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Este método roda em background enquanto a aplicação estiver ativa
        while (!stoppingToken.IsCancellationRequested)
        {
            // Aguarda até haver um job na fila
            var jobId = await _queue.DequeueAsync(stoppingToken);

            // ⚡ Fire-and-forget: não aguardamos, permitindo múltiplos jobs simultâneos
            _ = ProcessJobAsync(jobId, stoppingToken);
        }
    }
}
```

**Por que `_ = ProcessJobAsync(...)` e não `await ProcessJobAsync(...)`?**

Se usarmos `await`, o loop principal **ficaria bloqueado** até o job terminar — processando um job de cada vez. Com `_ = ...` (fire-and-forget), o loop volta imediatamente para `DequeueAsync` e pode iniciar vários jobs em paralelo.

### Diagrama do fluxo

```
POST /api/jobs
     │
     ▼
 [Endpoint]
  job.Status = Pending
  db.SaveChanges()         ← persiste imediatamente
  queue.EnqueueAsync(id)   ← publica na fila (instantâneo)
  return 201 { id }        ← resposta ao browser (<50ms)

     ┌──────────────────────────────────┐
     │   BackgroundService (sempre ativo)│
     │                                  │
     │   loop:                           │
     │     id = await DequeueAsync()    │◄── bloqueia até ter item
     │     _ = ProcessJobAsync(id)      │    (fire-and-forget)
     │                                  │
     │   ProcessJobAsync(id):           │
     │     job.Status = Running         │
     │     para step = 1..20:           │
     │       Task.Delay(1500ms)         │
     │       job.Progress += 5%         │
     │       db.SaveChanges()           │
     │       hub.SendAsync(progresso)   │
     └──────────────────────────────────┘
```

### Dapper no BackgroundService

Com Dapper, o acesso ao banco não exige escopo de DI.  
`IDbConnectionFactory` é registrado como **Singleton** e pode ser injetado diretamente no `JobProcessorService` (que também é Singleton). Cada job abre sua própria `IDbConnection`, que é descartada ao final:

```csharp
private async Task ProcessJobAsync(Guid jobId, CancellationToken ct)
{
    // Abre uma conexão exclusiva para este job
    using var connection = _dbFactory.CreateConnection();
    connection.Open();

    var job = await connection.QuerySingleOrDefaultAsync<JobExecution>(
        "SELECT * FROM JobExecutions WHERE Id = @Id", new { Id = jobId });

    // Atualiza progresso a cada etapa
    await connection.ExecuteAsync(
        "UPDATE JobExecutions SET Status = @Status, Progress = @Progress, Message = @Message WHERE Id = @Id",
        new { job.Status, job.Progress, job.Message, job.Id });
}
// A conexão é fechada e descartada pelo "using"
```

Isso elimina o problema de ciclo de vida Scoped × Singleton do EF Core, tornando o código mais simples.

---

## 5. Persistência: SQLite com Dapper

### Por que SQLite?

SQLite é um banco de dados relacional **embutido** (sem servidor) que funciona como um arquivo local. Ideal para:
- Projetos didáticos e exemplos
- Aplicações single-user ou baixa concorrência
- Protótipos e testes locais

Para produção com alta concorrência, substituir por PostgreSQL ou SQL Server.

### Por que Dapper?

**Dapper** é um micro-ORM criado pelo time do Stack Overflow. Diferente do Entity Framework Core (ORM completo com change tracking, migrations, LINQ), Dapper é minimalista:

| Característica | Dapper | Entity Framework Core |
|----------------|--------|----------------------|
| Abstração | Baixa (SQL explícito) | Alta (LINQ → SQL) |
| Performance | ⚡ Muito rápida | Boa (overhead de change tracking) |
| Curva de aprendizado | Baixa | Alta |
| Migrations | Manual (DDL puro) | Automáticas (`dotnet ef migrations`) |
| Change Tracking | ❌ Não | ✅ Sim |
| Queries complexas | SQL direto (total controle) | LINQ (abstração) |
| Boilerplate | Mínimo | Médio |

**Dapper é ideal quando:**
- Você quer escrever SQL e ter controle total das queries
- Performance é crítica e change tracking é overhead desnecessário
- O schema é estável e simples

### Modelo de dados

```csharp
public class JobExecution
{
    public Guid      Id          { get; set; } = Guid.NewGuid();
    public JobStatus Status      { get; set; } = JobStatus.Pending;
    public int       Progress    { get; set; } = 0;        // 0 a 100
    public DateTime  StartedAt   { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }             // null enquanto não terminar
    public string    Message     { get; set; } = "Aguardando processamento...";
}

public enum JobStatus { Pending = 0, Running = 1, Completed = 2, Failed = 3, Cancelled = 4 }
```

### Schema SQLite (DDL)

Criado na inicialização da aplicação por `DatabaseInitializer.Initialize()`:

```sql
CREATE TABLE IF NOT EXISTS JobExecutions (
    Id          TEXT    NOT NULL PRIMARY KEY,  -- Guid como string
    Status      INTEGER NOT NULL DEFAULT 0,    -- enum JobStatus
    Progress    INTEGER NOT NULL DEFAULT 0,
    StartedAt   TEXT    NOT NULL,              -- DateTime ISO 8601
    CompletedAt TEXT    NULL,
    Message     TEXT    NOT NULL DEFAULT ''
)
```

SQLite não possui tipos `UUID`, `BOOLEAN` ou `DATETIME` nativos — usa TEXT e INTEGER.

### Type Handlers: mapeamento de tipos

Dapper não sabe automaticamente converter `string → Guid` ou `string → DateTime` ao ler do SQLite. Registramos **Type Handlers** para fazer essa conversão:

```csharp
// Registrado uma vez no startup
DapperTypeHandlers.Register();

// Implementação
public class GuidTypeHandler : SqlMapper.TypeHandler<Guid>
{
    // Guid → TEXT ao escrever parâmetro SQL
    public override void SetValue(IDbDataParameter p, Guid v) => p.Value = v.ToString();

    // TEXT → Guid ao ler resultado
    public override Guid Parse(object value) => Guid.Parse(value.ToString()!);
}

public class DateTimeTypeHandler : SqlMapper.TypeHandler<DateTime>
{
    public override void SetValue(IDbDataParameter p, DateTime v) => p.Value = v.ToString("o");
    public override DateTime Parse(object v)
        => DateTime.Parse(v.ToString()!, null, DateTimeStyles.RoundtripKind);
}
```

### Fábrica de conexões (IDbConnectionFactory)

```csharp
// Interface — abstrai o provider de banco
public interface IDbConnectionFactory
{
    IDbConnection CreateConnection(); // retorna conexão FECHADA
}

// Implementação SQLite
public class SqliteConnectionFactory(string connectionString) : IDbConnectionFactory
{
    public IDbConnection CreateConnection() => new SqliteConnection(connectionString);
}

// Registro no DI como Singleton
builder.Services.AddSingleton<IDbConnectionFactory>(
    _ => new SqliteConnectionFactory(connectionString));
```

O chamador abre a conexão com `connection.Open()` e fecha ao sair do `using`:

```csharp
using var connection = dbFactory.CreateConnection();
connection.Open();
// ... usar Dapper aqui
// ao sair do using, a conexão é fechada e descartada
```

### Queries Dapper nos endpoints

```csharp
// INSERT — criação de job
await connection.ExecuteAsync(
    "INSERT INTO JobExecutions (Id, Status, Progress, StartedAt, CompletedAt, Message) " +
    "VALUES (@Id, @Status, @Progress, @StartedAt, @CompletedAt, @Message)",
    new { job.Id, job.Status, job.Progress, job.StartedAt, job.CompletedAt, job.Message });

// SELECT ALL — lista todos
var jobs = await connection.QueryAsync<JobExecution>(
    "SELECT * FROM JobExecutions ORDER BY StartedAt DESC");

// SELECT ONE — busca por Id
var job = await connection.QuerySingleOrDefaultAsync<JobExecution>(
    "SELECT * FROM JobExecutions WHERE Id = @Id", new { Id = id });

// UPDATE — atualiza progresso
await connection.ExecuteAsync(
    "UPDATE JobExecutions SET Status = @Status, Progress = @Progress, " +
    "CompletedAt = @CompletedAt, Message = @Message WHERE Id = @Id",
    new { job.Status, job.Progress, job.CompletedAt, job.Message, job.Id });
```

Dapper mapeia automaticamente as colunas SQL para as propriedades C# pelo nome (case-insensitive).

### EF Core Migrations vs. Dapper DDL manual

Com EF Core, usávamos `db.Database.EnsureCreated()`. Com Dapper, criamos a tabela manualmente via `DatabaseInitializer`:

```csharp
public static class DatabaseInitializer
{
    public static void Initialize(IDbConnectionFactory factory, ILogger logger)
    {
        using var connection = factory.CreateConnection();
        connection.Open();

        // CREATE TABLE IF NOT EXISTS = idempotente (seguro para reinicializar)
        connection.Execute("""
            CREATE TABLE IF NOT EXISTS JobExecutions (
                Id TEXT NOT NULL PRIMARY KEY, ...
            )
            """);
    }
}
```

Em produção com Dapper, use ferramentas de migration como **FluentMigrator** ou **DbUp** para controle de versão do schema.

---

## 6. Logging: Serilog com Rolling Files

### Por que Serilog?

O `ILogger` padrão do .NET é bom, mas limitado. **Serilog** oferece:
- **Structured logging**: propriedades como objetos (não só strings)
- **Sinks** plugáveis: Console, Arquivo, Seq, Elasticsearch, etc.
- **Rolling files**: um arquivo por dia, descarte automático de logs antigos
- **Enrichers**: adiciona contexto automático (requestId, thread, ambiente)

### Configuração no projeto

```csharp
// Program.cs — bootstrap logger (antes do host estar pronto)
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

// Depois, configuração completa via host
builder.Host.UseSerilog((ctx, services, config) => config
    .ReadFrom.Configuration(ctx.Configuration)    // lê appsettings.json
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        path: "logs/app-.txt",           // o "-" será substituído pela data
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 7));     // mantém últimos 7 dias
```

### Nível de log configurado em appsettings.json

```json
{
  "Serilog": {
    "MinimumLevel": {
      "Default": "Information",
      "Override": {
        "Microsoft": "Warning"
      }
    }
  }
}
```

### Exemplo de saída no arquivo de log

```
[2026-05-19 10:00:01 INF] BackgroundTaskApi.Services.JobProcessorService ▶  Job abc123... — processamento iniciado.
[2026-05-19 10:00:02 INF] BackgroundTaskApi.Services.JobProcessorService    Job abc123... |   5% | Etapa 01/20 | Executando etapa 1 de 20...
[2026-05-19 10:00:04 INF] BackgroundTaskApi.Services.JobProcessorService    Job abc123... |  10% | Etapa 02/20 | Executando etapa 2 de 20...
...
[2026-05-19 10:00:31 INF] BackgroundTaskApi.Services.JobProcessorService ✔  Job abc123... — concluído com sucesso.
```

---

## 7. Comunicação: Polling HTTP (Tela 1)

### Conceito

**Polling** significa que o cliente pergunta periodicamente ao servidor: *"há novidades?"*. É a abordagem mais simples para acompanhar progresso assíncrono.

```
t=0s   Angular ── GET /api/jobs ──► Backend ── retorna lista (snapshot) ──► Angular
t=2s   Angular ── GET /api/jobs ──► Backend ── retorna lista (snapshot) ──► Angular
t=4s   Angular ── GET /api/jobs ──► Backend ── retorna lista (snapshot) ──► Angular
...
```

### Implementação no Angular com RxJS

```typescript
// job.service.ts
pollJobs$() {
  return interval(2000).pipe(     // emite 0, 1, 2, ... a cada 2 segundos
    switchMap(() => this.getJobs()) // para cada tick, faz GET /api/jobs
  );
}
```

**Por que `switchMap` e não `mergeMap` ou `concatMap`?**

| Operador | Comportamento |
|----------|---------------|
| `mergeMap` | Executa todas as requisições em paralelo — pode receber respostas fora de ordem |
| `concatMap` | Aguarda a anterior terminar — pode atrasar o polling se a rede for lenta |
| `switchMap` ✅ | **Cancela a requisição anterior** ao emitir nova — garante sempre os dados mais recentes |

```typescript
// Componente — subscreve no init, cancela no destroy
ngOnInit(): void {
  this.pollingSubscription = this.jobService.pollJobs$().subscribe({
    next: jobs => (this.jobs = jobs),
  });
}

ngOnDestroy(): void {
  this.pollingSubscription?.unsubscribe(); // ⚠️ Essential: evita memory leak
}
```

### Prós e contras do Polling

| ✅ Vantagens | ❌ Desvantagens |
|-------------|----------------|
| Simples de implementar | Requisições desnecessárias quando nada muda |
| Funciona em qualquer firewall/proxy | Delay de até N segundos entre mudança e exibição |
| Sem estado persistente no servidor | Overhead de rede proporcional ao nº de clientes × frequência |
| Fácil de escalar horizontalmente | Não ideal para atualizações em tempo real |

---

## 8. Comunicação: WebSockets com SignalR (Tela 2)

### WebSocket: o protocolo

**WebSocket** é um protocolo de comunicação bidirecional e persistente sobre TCP. Diferentemente do HTTP (que é request-response), WebSocket mantém uma **conexão aberta** na qual qualquer lado pode enviar dados a qualquer momento.

**Handshake WebSocket:**
```
1. Cliente ── HTTP GET /hubs/progress ──────────► Servidor
              Upgrade: websocket
              Connection: Upgrade

2. Servidor ── HTTP 101 Switching Protocols ────► Cliente
              Upgrade: websocket

3. Conexão WebSocket estabelecida (bidirecional, persistente)
   Cliente ◄──── mensagens em tempo real ───────► Servidor
```

### SignalR: WebSocket com superpoderes

**ASP.NET Core SignalR** é uma biblioteca que abstrai WebSockets (e fallbacks como Long Polling e Server-Sent Events) com funcionalidades adicionais:

- **Reconexão automática**: tenta reconectar com backoff exponencial
- **Grupos e usuários**: envia para grupos específicos de clientes
- **Serialização automática**: objetos C# ↔ JSON ↔ objetos TypeScript
- **Fallback automático**: usa Long Polling se WebSocket não estiver disponível
- **Escalabilidade**: suporte a Azure SignalR Service, Redis Backplane

### Arquitetura Hub

```
IHubContext<ProgressHub>        ProgressHub
(injetado em qualquer serviço)  (gerencia conexões)
         │                              │
         │ SendAsync("ProgressUpdated", │
         │   jobDto)                    │◄── clientes conectados
         │                              │
         ▼                              ▼
    Servidor → Todos os clientes conectados recebem o evento
```

**Hub (backend)** — apenas registra conexões:
```csharp
public class ProgressHub : Hub
{
    // Hub passivo: não define métodos que clientes possam chamar.
    // A comunicação é unidirecional: servidor → cliente (push).
    // O servidor usa IHubContext<ProgressHub> para enviar dados.
}
```

**IHubContext** — usado em qualquer serviço do backend:
```csharp
// Injetado no JobProcessorService
private readonly IHubContext<ProgressHub> _hubContext;

// Notifica todos os clientes conectados
await _hubContext.Clients.All.SendAsync("ProgressUpdated", new {
    id       = job.Id,
    status   = job.Status.ToString(),
    progress = job.Progress,
    message  = job.Message
});
```

### Configuração no Program.cs

```csharp
builder.Services.AddSignalR();     // registra SignalR no DI

app.MapHub<ProgressHub>("/hubs/progress");   // mapeia o endpoint WebSocket
```

### Implementação no Angular

**Instalação do cliente:**
```bash
npm install @microsoft/signalr
```

**SignalrService:**
```typescript
connect(): void {
    // 1. Constrói a conexão com o hub
    this.hubConnection = new HubConnectionBuilder()
      .withUrl('/hubs/progress')                     // URL do hub
      .withAutomaticReconnect([0, 2000, 5000, 10000]) // backoff em ms
      .configureLogging(LogLevel.Warning)
      .build();

    // 2. Define o listener do evento "ProgressUpdated"
    //    Este callback é invocado PELO SERVIDOR a cada update de progresso
    this.hubConnection.on('ProgressUpdated', (job: JobExecution) => {
      const current = this.jobs$.value;
      const index   = current.findIndex(j => j.id === job.id);
      
      // Atualiza o job na lista (imutavelmente)
      const next = index >= 0
        ? current.map((j, i) => i === index ? job : j)
        : [job, ...current];
      
      this.jobs$.next(next);  // BehaviorSubject notifica todos os observers
    });

    // 3. Inicia a conexão (handshake WebSocket)
    this.hubConnection.start()
      .then(() => this.connectionState$.next('Conectado'));
}
```

**BehaviorSubject** mantém o estado atual e emite para novos assinantes imediatamente. Perfeito para representar uma lista que muda ao longo do tempo.

**No componente:**
```typescript
// Sem subscribe/unsubscribe manual — async pipe gerencia tudo
readonly jobs$ = this.signalrService.jobs$;

// Template
@for (job of jobs$ | async; track job.id) {
    <app-job-card [job]="job" />
}
```

### Reconexão automática

O cliente SignalR tenta reconectar automaticamente usando a estratégia configurada:

```typescript
.withAutomaticReconnect([0, 2000, 5000, 10000])
// Tenta reconectar:
//   imediatamente (0ms)
//   após 2 segundos
//   após 5 segundos
//   após 10 segundos
// Se falhar nas 4 tentativas → onclose() é chamado
```

Os eventos de ciclo de vida são usados para atualizar o indicador de conexão na UI:

```typescript
this.hubConnection.onreconnecting(() => this.connectionState$.next('Reconectando...'));
this.hubConnection.onreconnected(() => this.connectionState$.next('Conectado'));
this.hubConnection.onclose(() => this.connectionState$.next('Desconectado'));
```

### Prós e contras do SignalR

| ✅ Vantagens | ❌ Desvantagens |
|-------------|----------------|
| Atualizações em tempo real (sub-segundo) | Conexão persistente (mais recursos no servidor) |
| Sem requisições desnecessárias | Mais complexo para escalar (sticky sessions ou backplane) |
| Bidirecional: cliente também pode enviar | Alguns firewalls/proxies bloqueiam WebSockets |
| Reconexão automática | Estado de conexão precisa ser gerenciado |

---

## 9. Comparativo: Polling × SignalR × SSE

| Característica | Polling HTTP | Server-Sent Events (SSE) | SignalR (WebSocket) |
|----------------|-------------|--------------------------|---------------------|
| **Protocolo** | HTTP (req/res) | HTTP unidirecional | WebSocket (TCP) |
| **Direção** | Pull (cliente pergunta) | Push (servidor envia) | Push bidirecional |
| **Latência** | Até N segundos | Imediata | Imediata |
| **Conexão** | Sem estado | Persistente (uma via) | Persistente (duas vias) |
| **Overhead** | Alto (req/s × clientes) | Baixo | Muito baixo |
| **Firewall/Proxy** | ✅ Sem problemas | ✅ Sem problemas | ⚠️ Pode bloquear |
| **Reconexão** | Automática (novo req) | Nativa (EventSource) | Manual/configurável |
| **Complexidade** | ⭐ Baixa | ⭐⭐ Média | ⭐⭐⭐ Alta |
| **Escala** | ✅ Fácil | ✅ Fácil | ⚠️ Precisa de backplane |
| **Casos de uso** | Dashboard com refresh | Notificações, feeds | Chat, jogos, dashboards |

**Quando usar cada um:**
- **Polling**: dados mudam pouco, latência de segundos é aceitável, simplicidade é prioridade
- **SSE**: progresso em tempo real, log streaming, notificações — sem necessidade de envio do cliente
- **SignalR/WebSocket**: colaboração em tempo real, chat, jogos, dashboards com muitos usuários ativos

---

## 10. Frontend: Angular 19

### Standalone Components

Desde o Angular 17, standalone é o padrão. Componentes standalone **não precisam de NgModule**:

```typescript
@Component({
  selector:   'app-job-card',
  standalone: true,                // declara que é standalone
  imports:    [DatePipe, NgClass,  // importa diretamente o que precisa
               MatCardModule, MatProgressBarModule],
  template:   `...`,
})
export class JobCardComponent { }
```

Vantagens: tree-shaking melhor, menor boilerplate, lazy loading mais granular.

### Lazy Loading de Rotas

As duas telas são carregadas sob demanda com `loadComponent`:

```typescript
// app.routes.ts
export const routes: Routes = [
  {
    path: 'polling',
    loadComponent: () =>
      import('./components/polling-dashboard/polling-dashboard.component')
        .then(m => m.PollingDashboardComponent)
  },
  {
    path: 'signalr',
    loadComponent: () =>
      import('./components/signalr-dashboard/signalr-dashboard.component')
        .then(m => m.SignalrDashboardComponent)
  },
];
```

O bundle do componente é baixado **somente quando o usuário navegar para a rota**.

### Control Flow (@if, @for)

Angular 17 introduziu a nova sintaxe de control flow nativa (sem diretivas estruturais):

```html
<!-- Antes (diretivas) -->
<div *ngIf="jobs.length === 0">Vazio</div>
<div *ngFor="let job of jobs; trackBy: trackByFn">{{ job.id }}</div>

<!-- Agora (control flow — mais performático) -->
@if (jobs.length === 0) {
  <div>Vazio</div>
}
@for (job of jobs; track job.id) {
  <app-job-card [job]="job" />
}
```

### OnPush Change Detection

O `JobCardComponent` usa `ChangeDetectionStrategy.OnPush`:

```typescript
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  ...
})
```

Com `OnPush`, o Angular só re-renderiza o componente quando:
1. A referência do `@Input` mudar (ex.: novo objeto `job`)
2. Um Observable assinado via `async pipe` emitir novo valor
3. Um evento dentro do componente ocorrer

Isso evita renderizações desnecessárias, especialmente com muitos cards.

### AsyncPipe

O `async pipe` no template faz subscribe/unsubscribe automaticamente:

```html
<!-- Angular gerencia o ciclo de vida do Observable automaticamente -->
@if (jobs$ | async; as jobs) {
  @for (job of jobs; track job.id) {
    <app-job-card [job]="job" />
  }
}
```

Sem `async pipe`, precisaríamos de subscribe no `ngOnInit` e unsubscribe no `ngOnDestroy` — mais verboso e propenso a memory leaks.

---

## 11. Como Rodar o Projeto

### Pré-requisitos

- .NET 10 SDK: [https://dotnet.microsoft.com/download](https://dotnet.microsoft.com/download)
- Node.js 20+ e npm
- Angular CLI 19: `npm install -g @angular/cli@19`

### 1. Iniciar o Backend

```bash
cd background-task-test/backend/BackgroundTaskApi
dotnet run --launch-profile http
```

O backend estará disponível em:
- API: `http://localhost:5000`
- OpenAPI (Scalar): `http://localhost:5000/openapi/v1.json`
- Hub SignalR: `ws://localhost:5000/hubs/progress`

Logs gravados em: `backend/BackgroundTaskApi/logs/app-YYYYMMDD.txt`

### 2. Iniciar o Frontend

```bash
cd background-task-test/frontend/job-tracker
ng serve
```

O frontend estará disponível em: `http://localhost:4200`

O Angular CLI proxy redireciona:
- `/api/*` → `http://localhost:5000/api/*`
- `/hubs/*` → `http://localhost:5000/hubs/*` (WebSocket)

### 3. Usar a Aplicação

1. Acesse `http://localhost:4200`
2. Na aba **"Polling HTTP"**: clique em "Iniciar Processo" 1, 2 ou 3 vezes
   - Observe as barras de progresso avançando a cada ~2s
3. Na aba **"SignalR (WebSocket)"**: clique em "Iniciar Processo"
   - Observe o ponto verde de conexão e as barras avançando em tempo real
4. **Abra as duas abas simultaneamente** em janelas separadas para comparar a diferença de latência
5. Verifique os logs: `tail -f backend/BackgroundTaskApi/logs/app-*.txt`

### Testando a API diretamente

```bash
# Criar um job
curl -X POST http://localhost:5000/api/jobs

# Listar todos os jobs
curl http://localhost:5000/api/jobs

# Ver progresso de um job específico
curl http://localhost:5000/api/jobs/{id}
```

---

## 12. Exercícios para Aprendizado

### Nível Iniciante

1. **Altere a velocidade**: Mude o `Task.Delay(1500)` em `JobProcessorService` para 500ms. Observe como a barra avança mais rápido.

2. **Adicione mais informação**: Inclua o campo `TotalEtapas` no modelo `JobExecution` e exiba no card.

3. **Cancele um job**: Adicione um endpoint `DELETE /api/jobs/{id}` que muda o status para `Failed`. Adicione um botão de cancelar no `job-card`.

### Nível Intermediário

4. **Filtro por status**: Adicione botões de filtro no dashboard para mostrar apenas jobs `Running`, `Completed`, etc.

5. **Polling adaptativo**: Modifique o `pollJobs$()` para aumentar o intervalo para 10s quando não há jobs `Running`.

6. **Persistência no restart**: Ao iniciar o backend, busque jobs com status `Running` no banco e re-enfileire-os (recovery após crash).

### Nível Avançado

7. **SignalR por usuário**: Em vez de `Clients.All`, envie apenas para o cliente que criou o job. Use `Context.ConnectionId` e grupos do SignalR.

8. **Cancelamento real**: Implemente `CancellationTokenSource` por job e um endpoint que aciona o cancelamento. O job deve parar imediatamente ao ser cancelado.

9. **SSE como terceira abordagem**: Adicione uma terceira tela usando `Server-Sent Events` (sem SignalR). No Angular, use `new EventSource('/api/jobs/stream')`. Compare as três abordagens.

10. **Migre para PostgreSQL**: Substitua SQLite por PostgreSQL usando Docker Compose. Troque `Microsoft.Data.Sqlite` por `Npgsql` e adapte as queries DDL (ex.: `TEXT` → `UUID`, `INTEGER` → `INT`). Observe como o Dapper é agnóstico ao banco de dados.
