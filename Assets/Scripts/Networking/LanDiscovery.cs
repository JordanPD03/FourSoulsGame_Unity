using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

/// <summary>
/// Descubrimiento de salas en la red local (estilo "partidas LAN" de Minecraft).
/// El host anuncia su sala por broadcast UDP cada segundo; la pantalla "Unirse a sala" escucha esos anuncios y
/// arma la lista. No usa hilos: el anuncio se manda desde Update y la escucha lee lo pendiente en cada frame.
/// Formato del anuncio: "FSOULS1|idSala|puertoJuego|nombre|conectados|máximo|abierta(0/1)".
/// </summary>
public static class LanDiscovery
{
    public const int DiscoveryPort = 47777;
    private const string Magic = "FSOULS1";

    public class Room
    {
        public string id;
        public string name;
        public string address;
        public ushort port;
        public int players;
        public int maxPlayers;
        public bool open;
        public float lastSeen;
        public bool CanJoin => open && players < maxPlayers;
    }

    // ---------------- Anuncio (host) ----------------

    private static UdpClient s_sender;
    private static readonly string s_roomId = Guid.NewGuid().ToString("N").Substring(0, 12);

    public static string DefaultRoomName
    {
        get
        {
            string n = NetworkBootstrap.PlayerName;
            if (string.IsNullOrWhiteSpace(n)) try { n = Environment.UserName; } catch { }
            if (string.IsNullOrWhiteSpace(n)) try { n = Environment.MachineName; } catch { }
            return "Sala de " + (string.IsNullOrWhiteSpace(n) ? "Isaac" : n);
        }
    }

    public static void Announce(string roomName, ushort gamePort, int players, int maxPlayers, bool open)
    {
        try
        {
            if (s_sender == null) s_sender = new UdpClient { EnableBroadcast = true };
            string safeName = (roomName ?? "Sala").Replace("|", "/");
            byte[] data = Encoding.UTF8.GetBytes($"{Magic}|{s_roomId}|{gamePort}|{safeName}|{players}|{maxPlayers}|{(open ? 1 : 0)}");
            foreach (var target in BroadcastTargets())
            {
                try { s_sender.Send(data, data.Length, new IPEndPoint(target, DiscoveryPort)); } catch { }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[LanDiscovery] No se pudo anunciar la sala: " + e.Message);
        }
    }

    public static void StopAnnouncing()
    {
        try { s_sender?.Close(); } catch { }
        s_sender = null;
    }

    /// <summary>255.255.255.255 + el broadcast de cada interfaz activa (en Windows el general sale solo por una) + loopback
    /// (para probar dos instancias en la misma PC).</summary>
    private static List<IPAddress> BroadcastTargets()
    {
        var list = new List<IPAddress> { IPAddress.Broadcast, IPAddress.Loopback };
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                    byte[] ip = ua.Address.GetAddressBytes(), mask = ua.IPv4Mask.GetAddressBytes();
                    if (mask.Length != 4) continue;
                    var b = new byte[4];
                    for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~mask[i]);
                    var addr = new IPAddress(b);
                    if (!list.Contains(addr)) list.Add(addr);
                }
            }
        }
        catch { }
        return list;
    }

    // ---------------- Escucha (pantalla Unirse) ----------------

    private static UdpClient s_listener;
    private static readonly Dictionary<string, Room> s_rooms = new Dictionary<string, Room>();
    private const float RoomTimeout = 3.5f;

    public static bool IsListening => s_listener != null;
    public static string ListenError { get; private set; }

    public static void StartListening()
    {
        if (s_listener != null) return;
        s_rooms.Clear();
        ListenError = null;
        try
        {
            var u = new UdpClient();
            // Varias instancias en la misma PC pueden escuchar el mismo puerto (para probar host + cliente juntos)
            u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            u.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            u.EnableBroadcast = true;
            s_listener = u;
        }
        catch (Exception e)
        {
            ListenError = e.Message;
            Debug.LogWarning("[LanDiscovery] No se pudo escuchar salas LAN: " + e.Message);
        }
    }

    public static void StopListening()
    {
        try { s_listener?.Close(); } catch { }
        s_listener = null;
    }

    /// <summary>Lee los anuncios pendientes y devuelve las salas vistas hace poco (ordenadas: primero las que aceptan jugadores).</summary>
    public static List<Room> Poll()
    {
        float now = Time.unscaledTime;
        if (s_listener != null)
        {
            try
            {
                int guard = 0;
                while (s_listener.Available > 0 && guard++ < 64)
                {
                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = s_listener.Receive(ref ep);
                    Parse(Encoding.UTF8.GetString(data), ep.Address, now);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LanDiscovery] Error leyendo anuncios: " + e.Message);
            }
        }

        var result = new List<Room>();
        var stale = new List<string>();
        foreach (var kv in s_rooms)
        {
            if (now - kv.Value.lastSeen > RoomTimeout) stale.Add(kv.Key);
            else result.Add(kv.Value);
        }
        foreach (var k in stale) s_rooms.Remove(k);
        result.Sort((a, b) => a.CanJoin != b.CanJoin ? (a.CanJoin ? -1 : 1) : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private static void Parse(string msg, IPAddress from, float now)
    {
        var p = msg.Split('|');
        if (p.Length < 7 || p[0] != Magic) return;
        if (!ushort.TryParse(p[2], out var port) || !int.TryParse(p[4], out var players) || !int.TryParse(p[5], out var max)) return;
        string id = p[1];
        if (!s_rooms.TryGetValue(id, out var room))
        {
            room = new Room { id = id };
            s_rooms[id] = room;
            room.address = from.ToString();
        }
        // Si la misma sala llega por loopback y por la red, preferir la dirección de red (sirve también desde otra PC)
        if (room.address == null || (IPAddress.IsLoopback(IPAddress.Parse(room.address)) && !IPAddress.IsLoopback(from)))
            room.address = from.ToString();
        room.port = port;
        room.name = p[3];
        room.players = players;
        room.maxPlayers = max;
        room.open = p[6] == "1";
        room.lastSeen = now;
    }
}
