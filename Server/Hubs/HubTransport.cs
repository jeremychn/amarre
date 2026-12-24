using Microsoft.AspNetCore.Http.Connections;

namespace Remotely.Server.Hubs;

public static class HubTransport
{
    // Sans WebSocket, SignalR passe au sondage long : une requête reste ouverte jusqu'au prochain message.
    // Durée par défaut : 90 s, plus que le délai de nginx et de beaucoup de proxys (60 s). Le proxy coupait
    // la requête (504) et le poste se reconnectait toutes les minutes. Un message part toujours sans attendre.
    public static void Configure(HttpConnectionDispatcherOptions options)
    {
        options.LongPolling.PollTimeout = TimeSpan.FromSeconds(45);
    }
}
