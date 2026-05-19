using BackgroundTaskApi.Data;
using BackgroundTaskApi.Endpoints;
using BackgroundTaskApi.Hubs;
using BackgroundTaskApi.Services;
using Serilog;

// ─── Bootstrap logger: usado antes do host estar pronto ──────────────────────
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("Iniciando BackgroundTaskApi (.NET 10)...");

    var builder = WebApplication.CreateBuilder(args);

    // ─── Serilog ──────────────────────────────────────────────────────────────
    // Leitura de configuração do appsettings.json + sinks adicionais
    builder.Host.UseSerilog((ctx, services, config) => config
        .ReadFrom.Configuration(ctx.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console(
            outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}")
        .WriteTo.File(
            path: "logs/app-.txt",
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 7,
            outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss} {Level:u3}] {SourceContext} {Message:lj} {Properties:j}{NewLine}{Exception}"));

    // ─── Dapper + SQLite ──────────────────────────────────────────────────────
    // Registra type handlers uma única vez antes de qualquer consulta.
    // Necessário para Guid↔TEXT e DateTime↔TEXT (SQLite não tem tipos nativos).
    DapperTypeHandlers.Register();

    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
                           ?? "Data Source=jobs.db";

    // IDbConnectionFactory: Singleton — cria conexões sob demanda
    builder.Services.AddSingleton<IDbConnectionFactory>(
        _ => new SqliteConnectionFactory(connectionString));

    // ─── SignalR (WebSockets) ─────────────────────────────────────────────────
    // Embutido no SDK do ASP.NET Core — sem pacotes externos necessários
    builder.Services.AddSignalR();

    // ─── CORS: permite que o Angular (localhost:4200) acesse o backend ────────
    // AllowCredentials() é obrigatório para SignalR WebSockets
    builder.Services.AddCors(options =>
        options.AddPolicy("AngularDev", policy =>
            policy
                .WithOrigins("http://localhost:4200")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()));

    // ─── OpenAPI ──────────────────────────────────────────────────────────────
    builder.Services.AddOpenApi();

    // ─── Fila de background + serviço processador ────────────────────────────
    // BackgroundTaskQueue é Singleton (compartilhado entre endpoints e o serviço)
    // JobCancellationRegistry é Singleton (compartilhado entre endpoint /cancel e o serviço)
    // JobProcessorService é IHostedService — inicia com a aplicação
    builder.Services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
    builder.Services.AddSingleton<IJobCancellationRegistry, JobCancellationRegistry>();
    builder.Services.AddHostedService<JobProcessorService>();

    var app = builder.Build();

    // ─── Inicializa o banco SQLite (cria tabelas se não existirem) ────────────
    var dbFactory = app.Services.GetRequiredService<IDbConnectionFactory>();
    DatabaseInitializer.Initialize(dbFactory, app.Logger);

    // ─── Pipeline HTTP ────────────────────────────────────────────────────────
    if (app.Environment.IsDevelopment())
        app.MapOpenApi(); // Disponível em /openapi/v1.json

    app.UseSerilogRequestLogging(); // Loga cada requisição HTTP com duração
    app.UseCors("AngularDev");

    // ─── Endpoints ────────────────────────────────────────────────────────────
    app.MapHub<ProgressHub>("/hubs/progress"); // WebSocket SignalR
    app.MapJobEndpoints();                     // REST Minimal API

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Aplicação encerrada inesperadamente.");
}
finally
{
    Log.CloseAndFlush();
}
