using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Guardar / cargar / reconectar / pausar en red.
/// - Cada PC manda su ID al conectarse (RegisterMachineServerRpc). Los guardados recuerdan qué PC ocupaba cada asiento.
/// - Cargar: el host abre la sala con el guardado; cada PC vuelve a su asiento y, cuando están todos, el host manda la foto
///   (en partes) y todos la aplican (GameManager.ApplySnapshot). Luego el servidor sigue el turno.
/// - Desconexión en partida: pausa "Esperando a X". Si esa PC vuelve a entrar, todos recargan el último guardado.
/// - Pausa del host (F11 / menú): todos ven la pausa; el reloj de la partida (GameClock) se detiene.
/// </summary>
public partial class NetworkGameBridge
{
    // ---- Servidor ----
    private GameSnapshot _loadSnap;
    private string _loadPath;
    private readonly Dictionary<ulong, string> _machineByClient = new Dictionary<ulong, string>();
    private string[] _seatMachine = new string[0];
    private bool _gameRunning;
    private readonly HashSet<int> _droppedSeats = new HashSet<int>();
    private bool _hostPaused;
    private bool _reloading;
    private readonly HashSet<ulong> _loadAcks = new HashSet<ulong>();
    private readonly Dictionary<int, int> _seatLoadState = new Dictionary<int, int>(); // asiento → 1 conectando (recibiendo la partida), 2 listo
    private string _loadJson;
    private bool _loadStarted;

    // ---- Cliente ----
    private StringBuilder _loadBuffer;
    private GameSnapshot _clientLoadSnap;

    // ---- Estado visible (todos los procesos) ----
    public static bool HostPaused { get; private set; }
    public static string WaitingForText { get; private set; } = "";
    public static string LoadStatusText { get; private set; } = "";
    /// <summary>Asientos de la partida que se está cargando: "nombre|personaje|estado;..." (estado 0 falta, 1 conectando, 2 listo).</summary>
    public static string LoadSeatsText { get; private set; } = "";
    /// <summary>Motivo con el que el host rechazó a este cliente (se muestra en el aviso al desconectarse).</summary>
    public static string LastRejectReason { get; private set; }

    public bool IsLoadMode => _loadSnap != null && !_gameRunning;
    public bool GameRunning => _gameRunning;

    public static void ResetPauseStatics()
    {
        HostPaused = false;
        WaitingForText = "";
        LoadStatusText = "";
        LoadSeatsText = "";
        LastRejectReason = null;
    }

    // ============================================================ Identidad de la PC

    private void Server_ReadPendingLoad()
    {
        var path = NetworkBootstrap.PendingLoadPath;
        NetworkBootstrap.ClearPendingLoad();
        _loadSnap = null; _loadPath = null;
        if (!string.IsNullOrEmpty(path))
        {
            _loadSnap = SaveFiles.Read(path);
            _loadPath = path;
            if (_loadSnap == null) Debug.LogWarning($"[Save] No se pudo leer el guardado {path}: se empieza una partida nueva");
        }
        if (_loadSnap == null) { SaveFiles.LastSavePath = null; SaveFiles.LastSavedBody = null; }
    }

    [ServerRpc(RequireOwnership = false)]
    private void RegisterMachineServerRpc(string machineId, ServerRpcParams rpcParams = default)
    {
        Server_RegisterMachine(rpcParams.Receive.SenderClientId, machineId);
    }

    private void Server_RegisterMachine(ulong clientId, string machineId)
    {
        if (!IsServer) return;
        _machineByClient[clientId] = machineId;
        if (_loadSnap != null && !_gameRunning) { Server_SeatForLoad(clientId, machineId); return; }
        if (_gameRunning) { Server_HandleReconnect(clientId, machineId); return; }
        if (clientIdToPlayerIndex.TryGetValue(clientId, out var seat)) SetSeatMachine(seat, machineId);
    }

    /// <summary>Al asignar un asiento: anota su PC si ya se conoce.</summary>
    private void NoteSeatMachine(ulong clientId, int seat)
    {
        if (seat >= 0 && _machineByClient.TryGetValue(clientId, out var m) && !string.IsNullOrEmpty(m)) SetSeatMachine(seat, m);
    }

    private void SetSeatMachine(int seat, string machineId)
    {
        var gm = GameManager.Instance;
        int n = Mathf.Max(seat + 1, gm != null ? gm.GetAllPlayers().Count : 0);
        if (_seatMachine.Length < n) System.Array.Resize(ref _seatMachine, n);
        _seatMachine[seat] = machineId;
    }

    /// <summary>ID de PC de cada asiento (para guardarlo en la partida).</summary>
    private string[] SeatMachines()
    {
        var gm = GameManager.Instance;
        int n = gm != null ? gm.GetAllPlayers().Count : _seatMachine.Length;
        var arr = new string[n];
        for (int i = 0; i < n; i++) arr[i] = i < _seatMachine.Length ? _seatMachine[i] : null;
        foreach (var kv in clientIdToPlayerIndex)
            if (kv.Value >= 0 && kv.Value < n && _machineByClient.TryGetValue(kv.Key, out var m)) arr[kv.Value] = m;
        return arr;
    }

    private string SeatName(int seat)
    {
        var p = GameManager.Instance != null ? GameManager.Instance.GetPlayer(seat) : null;
        if (p == null) return $"Jugador {seat + 1}";
        return $"{p.playerName} ({p.character})";
    }

    [ClientRpc]
    private void RejectedClientRpc(string reason, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        Debug.LogWarning($"[Save] El host rechazó la conexión: {reason}");
        LoadStatusText = reason;
        LoadSeatsText = "";
        LastRejectReason = reason;
    }

    private IEnumerator DisconnectAfter(ulong clientId, float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        if (NetworkManager != null && NetworkManager.IsServer && NetworkManager.ConnectedClientsIds.Contains(clientId)) NetworkManager.DisconnectClient(clientId);
    }

    private void Reject(ulong clientId, string reason)
    {
        RejectedClientRpc(reason, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } });
        StartCoroutine(DisconnectAfter(clientId, 1.5f));
    }

    // ============================================================ Cargar partida

    private void Server_BeginLoadMode()
    {
        _seatMachine = _loadSnap.players.Select(p => p.machineId).ToArray();
        _loadJson = SaveFiles.ToJson(_loadSnap);
        _seatLoadState.Clear();
        _loadStarted = false;
        Server_RegisterMachine(NetworkManager.ServerClientId, SaveFiles.MachineId);
        BroadcastLoadStatus();
    }

    private void Server_SeatForLoad(ulong clientId, string machineId)
    {
        if (clientIdToPlayerIndex.ContainsKey(clientId)) return;
        int count = _loadSnap.players.Count;
        bool Taken(int s) => clientIdToPlayerIndex.ContainsValue(s);
        int seat = -1;
        for (int i = 0; i < count && seat < 0; i++) if (!Taken(i) && _seatMachine[i] == machineId) seat = i;
        for (int i = 0; i < count && seat < 0; i++) if (!Taken(i) && string.IsNullOrEmpty(_seatMachine[i])) seat = i;
        if (seat < 0 && clientId == NetworkManager.ServerClientId) // el host cambió de PC: toma el primer asiento libre
            for (int i = 0; i < count && seat < 0; i++) if (!Taken(i)) seat = i;
        if (seat < 0)
        {
            Reject(clientId, "Esta partida guardada no incluye esta PC.");
            return;
        }
        clientIdToPlayerIndex[clientId] = seat;
        nextPlayerIndexToAssign = clientIdToPlayerIndex.Count;
        SetSeatMachine(seat, machineId);
        Debug.Log($"[Save] Cliente {clientId} vuelve a su asiento {seat} ({_loadSnap.players[seat].name})");
        AssignPlayerIndexClientRpc(seat, count, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } });
        if (clientId == NetworkManager.ServerClientId) _seatLoadState[seat] = 2; // el host ya tiene la partida
        else { _seatLoadState[seat] = 1; Server_SendLoadTo(clientId); } // "Conectando..." mientras recibe la partida
        BroadcastLoadStatus();
        Server_CheckAllLoadReady();
    }

    /// <summary>Manda la partida guardada (en partes) a un cliente apenas entra; la guarda y avisa (LoadReceivedServerRpc).</summary>
    private void Server_SendLoadTo(ulong clientId)
    {
        var p = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } };
        string json = _loadJson ?? SaveFiles.ToJson(_loadSnap);
        const int chunk = 3000;
        int total = Mathf.Max(1, (json.Length + chunk - 1) / chunk);
        for (int i = 0; i < total; i++)
        {
            int start = i * chunk;
            LoadChunkClientRpc(i, total, json.Substring(start, Mathf.Min(chunk, json.Length - start)), p);
        }
    }

    [ServerRpc(RequireOwnership = false)]
    private void LoadReceivedServerRpc(ServerRpcParams rpcParams = default)
    {
        if (_loadSnap == null || _loadStarted) return;
        if (!clientIdToPlayerIndex.TryGetValue(rpcParams.Receive.SenderClientId, out var seat)) return;
        _seatLoadState[seat] = 2;
        BroadcastLoadStatus();
        Server_CheckAllLoadReady();
    }

    private void Server_CheckAllLoadReady()
    {
        if (_loadSnap == null || _loadStarted) return;
        for (int i = 0; i < _loadSnap.players.Count; i++)
            if (!_seatLoadState.TryGetValue(i, out var st) || st != 2) return;
        _loadStarted = true;
        StartCoroutine(Server_LoadFlow());
    }

    private void BroadcastLoadStatus()
    {
        if (_loadSnap == null) return;
        var seats = new List<string>();
        for (int i = 0; i < _loadSnap.players.Count; i++)
        {
            var p = _loadSnap.players[i];
            int st = clientIdToPlayerIndex.ContainsValue(i) && _seatLoadState.TryGetValue(i, out var s) ? s : 0;
            string name = (p.name ?? $"Jugador {i + 1}").Replace("|", "").Replace(";", "");
            seats.Add($"{name}|{p.character}|{st}");
        }
        bool all = _seatLoadState.Count(kv => kv.Value == 2) >= _loadSnap.players.Count;
        string title = all ? "Cargando partida guardada..." : "Cargando partida guardada\n<size=55%><color=#bbbbbb>Esperando a que entren todos los jugadores de esta partida</color></size>";
        LoadStatusClientRpc(title, string.Join(";", seats));
    }

    [ClientRpc]
    private void LoadStatusClientRpc(string text, string seats) { LoadStatusText = text; LoadSeatsText = seats; }

    private IEnumerator Server_LoadFlow()
    {
        yield return new WaitForSecondsRealtime(0.5f);
        _loadAcks.Clear();
        ApplyLoadClientRpc();
        int expected = clientIdToPlayerIndex.Keys.Count(c => c != NetworkManager.ServerClientId);
        float end = Time.realtimeSinceStartup + 20f;
        while (_loadAcks.Count < expected && Time.realtimeSinceStartup < end) yield return null;
        if (_loadAcks.Count < expected) Debug.LogWarning($"[Save] Solo {_loadAcks.Count}/{expected} clientes confirmaron la carga; se sigue igual");

        var gm = GameManager.Instance;
        _cardRegistry = gm.BuildCardRegistry();
        gm.ApplySnapshot(_loadSnap, _cardRegistry, LocalPlayerIndex);
        LoadStatusClientRpc("", "");
        LoadStatusText = "";
        LoadSeatsText = "";
        _loadJson = null;
        SubscribeGameplayMirrors();
        SaveFiles.LastSavePath = _loadPath;
        SaveFiles.LastSavedBody = GameManager.ComparableBody(gm.CaptureSnapshot(_loadSnap.startOfTurn, _loadSnap.turnPlayer, SeatMachines()));
        var snap = _loadSnap;
        _loadSnap = null;
        yield return new WaitForSecondsRealtime(0.4f);
        gm.BeginTurnFromSnapshot(snap);
    }

    [ClientRpc]
    private void LoadChunkClientRpc(int index, int total, string part, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        if (index == 0) _loadBuffer = new StringBuilder();
        if (_loadBuffer == null) return;
        _loadBuffer.Append(part);
        if (index < total - 1) return;
        _clientLoadSnap = SaveFiles.FromJson(_loadBuffer.ToString());
        _loadBuffer = null;
        if (_clientLoadSnap == null) { Debug.LogError("[Save] La partida recibida del host no se pudo leer"); return; }
        LoadReceivedServerRpc(); // listo: se aplica cuando estén todos (ApplyLoadClientRpc)
    }

    [ClientRpc]
    private void ApplyLoadClientRpc()
    {
        if (IsServer) return;
        var snap = _clientLoadSnap;
        _clientLoadSnap = null;
        if (snap == null) { Debug.LogError("[Save] El host empezó la partida pero no llegó el guardado"); return; }
        var gm = GameManager.Instance;
        (CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include))?.HideSelectionPanel();
        _cardRegistry = gm.BuildCardRegistry();
        gm.ApplySnapshot(snap, _cardRegistry, LocalPlayerIndex);
        LoadStatusText = "";
        LoadSeatsText = "";
        LoadAppliedServerRpc();
    }

    [ServerRpc(RequireOwnership = false)]
    private void LoadAppliedServerRpc(ServerRpcParams rpcParams = default) { _loadAcks.Add(rpcParams.Receive.SenderClientId); }

    // ============================================================ Guardar

    /// <summary>Autoguardado silencioso al empezar cada turno (antes de sus efectos).</summary>
    private void Server_OnTurnStartingForSave(int playerIndex)
    {
        var gm = GameManager.Instance;
        if (!IsServer || gm == null || gm.IsGameOver || _reloading) return;
        var snap = gm.CaptureSnapshot(true, playerIndex, SeatMachines());
        if (SaveFiles.Write(snap, true) != null) SaveFiles.LastSavedBody = GameManager.ComparableBody(snap);
    }

    /// <summary>Partida recién empezada (el primer turno no pasa por el autoguardado): se guarda apenas no haya nada en curso.</summary>
    private IEnumerator Server_AutosaveWhenIdle()
    {
        var gm = GameManager.Instance;
        float end = Time.realtimeSinceStartup + 120f;
        while (gm != null && SaveFiles.LastSavePath == null && Time.realtimeSinceStartup < end)
        {
            if (gm.IsIdleForSave())
            {
                var snap = gm.CaptureSnapshot(false, CurrentPlayerIdx(gm), SeatMachines());
                if (SaveFiles.Write(snap, true) != null) SaveFiles.LastSavedBody = GameManager.ComparableBody(snap);
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }

    private static int CurrentPlayerIdx(GameManager gm) => gm.GetAllPlayers().IndexOf(gm.GetCurrentPlayer());

    /// <summary>Solo el host. Devuelve false (con el motivo) si no se puede guardar ahora.</summary>
    public static bool TrySaveNow(out string message)
    {
        message = null;
        var b = Instance; var gm = GameManager.Instance;
        if (b == null || !b.IsSpawned || !b.IsServer || gm == null) { message = "Solo el host puede guardar."; return false; }
        if (gm.IsGameOver) { message = "La partida ya terminó."; return false; }
        if (!gm.IsIdleForSave()) { message = "Termina las acciones pendientes para guardar."; return false; }
        var snap = gm.CaptureSnapshot(false, CurrentPlayerIdx(gm), b.SeatMachines());
        if (SaveFiles.Write(snap, false) == null) { message = "No se pudo escribir el archivo."; return false; }
        SaveFiles.LastSavedBody = GameManager.ComparableBody(snap);
        message = "Partida guardada.";
        return true;
    }

    public static bool CanSaveNow()
    {
        var b = Instance; var gm = GameManager.Instance;
        return b != null && b.IsSpawned && b.IsServer && gm != null && !gm.IsGameOver && gm.IsIdleForSave();
    }

    /// <summary>Host: ¿hay progreso que no está en ningún guardado? (con algo en curso, siempre sí)</summary>
    public static bool HasUnsavedChanges()
    {
        var b = Instance; var gm = GameManager.Instance;
        if (b == null || !b.IsSpawned || !b.IsServer || gm == null || gm.IsGameOver || !b._gameRunning) return false;
        if (string.IsNullOrEmpty(SaveFiles.LastSavedBody) || !gm.IsIdleForSave()) return true;
        var body = GameManager.ComparableBody(gm.CaptureSnapshot(false, CurrentPlayerIdx(gm), b.SeatMachines()));
        return body != SaveFiles.LastSavedBody;
    }

    // ============================================================ Desconexión y reconexión

    private void Server_HandleClientDisconnectedInGame(ulong clientId)
    {
        if (!IsServer || _sessionEnding || _reloading) return;
        _machineByClient.TryGetValue(clientId, out var leftMachine);
        _machineByClient.Remove(clientId);
        var gm = GameManager.Instance;
        if (!clientIdToPlayerIndex.TryGetValue(clientId, out var seat)) return;
        // Se recuerda la PC de ese asiento para reconocerla al volver (en una partida nueva el asiento podía no tenerla anotada,
        // y al reconectar salía "Esta PC no estaba en la partida")
        if (!string.IsNullOrEmpty(leftMachine)) SetSeatMachine(seat, leftMachine);
        if (_loadSnap != null && !_gameRunning) // esperando a los jugadores de un guardado: se libera su asiento
        {
            if (_loadStarted) return;
            clientIdToPlayerIndex.Remove(clientId);
            _seatLoadState.Remove(seat);
            nextPlayerIndexToAssign = clientIdToPlayerIndex.Count;
            BroadcastLoadStatus();
            return;
        }
        if (!_gameRunning || gm == null || gm.IsGameOver) return;
        clientIdToPlayerIndex.Remove(clientId);
        _droppedSeats.Add(seat);
        Debug.Log($"[Save] Se desconectó {SeatName(seat)}: partida en pausa esperando que vuelva");
        BroadcastPauseState();
    }

    private void Server_HandleReconnect(ulong clientId, string machineId)
    {
        if (clientIdToPlayerIndex.ContainsKey(clientId)) return;
        if (_droppedSeats.Count == 0) { Reject(clientId, "La partida ya empezó."); return; }
        int seat = _droppedSeats.FirstOrDefault(s => s < _seatMachine.Length && _seatMachine[s] == machineId && !string.IsNullOrEmpty(machineId));
        bool match = _droppedSeats.Contains(seat) && seat < _seatMachine.Length && _seatMachine[seat] == machineId;
        if (!match) { Reject(clientId, "Esta PC no estaba en la partida."); return; }
        if (string.IsNullOrEmpty(SaveFiles.LastSavePath) || !System.IO.File.Exists(SaveFiles.LastSavePath))
        {
            Reject(clientId, "No hay un guardado al que volver. El host debe guardar y salir.");
            return;
        }
        Debug.Log($"[Save] {SeatName(seat)} volvió: todos recargan el último guardado ({SaveFiles.LastSavePath})");
        Server_ReloadLatestForAll();
    }

    /// <summary>Todos vuelven a entrar a la partida desde el último guardado (el host reabre la sala, los clientes se reconectan solos).</summary>
    private void Server_ReloadLatestForAll()
    {
        if (_reloading) return;
        _reloading = true;
        _sessionEnding = true;
        ReloadSaveClientRpc();
        StartCoroutine(HostReloadAfterDelay(SaveFiles.LastSavePath));
    }

    private IEnumerator HostReloadAfterDelay(string path)
    {
        yield return new WaitForSecondsRealtime(0.6f);
        NetworkBootstrap.HostReloadSave(path);
    }

    [ClientRpc]
    private void ReloadSaveClientRpc()
    {
        if (IsServer) return;
        LoadStatusText = "Volviendo al último guardado...";
        NetworkBootstrap.RejoinForRematch();
    }

    // ============================================================ Pausa

    /// <summary>Solo el host: pausar / reanudar la partida para todos (F11 o el menú de pausa).</summary>
    public static void RequestTogglePause()
    {
        var b = Instance;
        if (b == null || !b.IsSpawned || !b.IsServer || !b._gameRunning) return;
        var gm = GameManager.Instance;
        if (gm == null || gm.IsGameOver) return;
        b._hostPaused = !b._hostPaused;
        b.BroadcastPauseState();
    }

    public static bool IsLocalHost => Instance != null && Instance.IsSpawned && Instance.IsServer;

    private void BroadcastPauseState()
    {
        string waiting = string.Join(", ", _droppedSeats.OrderBy(s => s).Select(SeatName));
        PauseStateClientRpc(_hostPaused, waiting);
    }

    [ClientRpc]
    private void PauseStateClientRpc(bool hostPaused, string waiting)
    {
        ApplyPauseLocal(hostPaused, waiting);
    }

    private static void ApplyPauseLocal(bool hostPaused, string waiting)
    {
        HostPaused = hostPaused;
        WaitingForText = waiting ?? "";
        bool paused = hostPaused || !string.IsNullOrEmpty(WaitingForText);
        GameClock.SetPaused(paused);
        var gm = GameManager.Instance;
        if (gm == null || !gm.IsGameOver) Time.timeScale = paused ? 0f : 1f;
        PauseMenuUI.Ensure();
    }

    // ============================================================ Mensajes en pantalla

    /// <summary>OnGUI: mientras se carga un guardado el estado lo muestra PauseMenuUI (con TMP); no se dibuja otro mensaje encima.</summary>
    private bool DrawSaveMessages() => !string.IsNullOrEmpty(LoadStatusText);
}
