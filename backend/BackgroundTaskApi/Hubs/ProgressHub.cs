using Microsoft.AspNetCore.SignalR;

namespace BackgroundTaskApi.Hubs;

/// <summary>
/// Hub do SignalR que gerencia conexões WebSocket dos clientes Angular.
///
/// Este Hub é PASSIVO — apenas registra conexões/desconexões.
/// A comunicação é UNIDIRECIONAL: servidor → cliente (push).
///
/// O servidor envia dados usando IHubContext<ProgressHub>, injetado nos serviços.
/// Os clientes NÃO precisam chamar métodos no hub; só precisam se conectar.
///
/// Mapeado em: /hubs/progress (configurado no Program.cs)
/// Evento emitido: "ProgressUpdated" (escutado pelo Angular via @microsoft/signalr)
/// </summary>
public class ProgressHub : Hub
{
    private readonly ILogger<ProgressHub> _logger;

    public ProgressHub(ILogger<ProgressHub> logger) => _logger = logger;

    public override Task OnConnectedAsync()
    {
        _logger.LogInformation(
            "Cliente SignalR conectado: {ConnectionId} | Total de conexões ativas registradas.",
            Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogInformation(
            "Cliente SignalR desconectado: {ConnectionId}",
            Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
