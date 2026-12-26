using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

/// <summary>
/// Arranque del prototipo de red local (loopback). Se crea 100% por código para no
/// tener que tocar MainScene.unity a mano: agrega un NetworkManager + UnityTransport
/// apuntando a 127.0.0.1, y muestra dos botones simples (Host / Join) mientras nadie
/// se conectó.
///
/// El prefab de red del puente de estado (NetworkGameBridge) SÍ debe existir como un
/// asset real en Assets/Resources/NetworkGameBridge.prefab (ver instrucciones en el
/// chat) — construirlo 100% en runtime (sin pasar por el pipeline de assets de Unity)
/// generaba un GlobalObjectIdHash inconsistente entre el host y el cliente, lo que
/// rompía el emparejamiento del objeto de red al spawnear.
///
/// No requiere ubicarlo en ninguna escena: [RuntimeInitializeOnLoadMethod] lo crea
/// automáticamente antes de que cargue la primera escena.
/// </summary>
public class NetworkBootstrap : MonoBehaviour
{
    private const string LoopbackAddress = "127.0.0.1";
    private const ushort LoopbackPort = 7777;
    private const string BridgePrefabResourceName = "NetworkGameBridge";

    private static NetworkBootstrap _instance;

    // Elegido en pantalla antes de tocar "Host". NetworkGameBridge lo lee al arrancar
    // el servidor para recortar la lista de jugadores y agilizar las pruebas.
    public static int DesiredPlayerCount { get; private set; } = 4;

    // ---- Arranque pedido desde el menú principal (se ejecuta al cargar la escena de la partida) ----
    private enum PendingStart { None, Host, Join }
    private static PendingStart s_pending = PendingStart.None;
    private static string s_joinAddress = LoopbackAddress;
    private static ushort s_joinPort = LoopbackPort;
    private static bool s_startedFromMenu;
    private const string MenuSceneName = "MainMenu";
    private float _announceTimer;
    // Revancha: el cliente se reconecta solo al mismo host (que está recreando la sala); reintenta unas veces
    private static int s_rematchRetries;
    private static float s_joinDelay;
    private const string GameSceneName = "MainScene";

    /// <summary>Menú → "Crear sala": al cargar la partida se inicia como host con esa cantidad de jugadores.</summary>
    public static void RequestHost(int players)
    {
        DesiredPlayerCount = Mathf.Clamp(players, 2, 4);
        s_pending = PendingStart.Host;
        PendingLoadPath = null;
    }

    /// <summary>Partida guardada que el host va a continuar al abrir la sala (null = partida nueva).</summary>
    public static string PendingLoadPath { get; private set; }
    public static void ClearPendingLoad() { PendingLoadPath = null; }

    /// <summary>Menú → "Cargar partida": se abre la sala con los jugadores de ese guardado.</summary>
    public static bool RequestHostLoad(string path)
    {
        var snap = SaveFiles.Read(path);
        if (snap == null || snap.players == null || snap.players.Count < 1) return false;
        RequestHost(snap.players.Count);
        DesiredPlayerCount = Mathf.Clamp(snap.players.Count, 1, 4);
        PendingLoadPath = path;
        return true;
    }

    /// <summary>En partida (host): volver a abrir la sala con ese guardado (un jugador reconectó → todos vuelven al último guardado).</summary>
    public static void HostReloadSave(string path)
    {
        s_startedFromMenu = false;
        if (_instance != null && _instance._networkManager != null && (_instance._networkManager.IsServer || _instance._networkManager.IsClient))
            _instance._networkManager.Shutdown();
        CleanupGameSession();
        if (!RequestHostLoad(path)) { UnityEngine.SceneManagement.SceneManager.LoadScene(MenuSceneName); return; }
        UnityEngine.SceneManagement.SceneManager.LoadScene(GameSceneName);
    }

    /// <summary>Menú → "Unirse": al cargar la partida se conecta a esa dirección.</summary>
    public static void RequestJoin(string address, ushort port = LoopbackPort)
    {
        s_joinAddress = string.IsNullOrWhiteSpace(address) ? LoopbackAddress : address.Trim();
        s_joinPort = port == 0 ? LoopbackPort : port;
        s_pending = PendingStart.Join;
    }

    /// <summary>Nombre con el que se anuncia la sala en la red local.</summary>
    public static string RoomName { get; set; } = LanDiscovery.DefaultRoomName;

    /// <summary>Mientras hay una sala hosteada, anunciarla en la red local una vez por segundo (la ven los que buscan salas).</summary>
    private void Update()
    {
        if (_networkManager == null || !_networkManager.IsServer) return;
        _announceTimer -= Time.unscaledDeltaTime;
        if (_announceTimer > 0f) return;
        _announceTimer = 1f;
        var bridge = NetworkGameBridge.Instance;
        int players = bridge != null ? bridge.ConnectedPlayerCount : 1;
        int max = DesiredPlayerCount;
        LanDiscovery.Announce(RoomName, LoopbackPort, players, max, players < max);
    }

    /// <summary>Pantalla de victoria → salir de la partida. playAgain: el host vuelve a crear la sala (misma cantidad de
    /// jugadores) y el cliente vuelve al menú con la lista de salas abierta para reingresar.</summary>
    public static void LeaveGame(bool playAgain)
    {
        bool wasNetworkedEarly = NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.IsSpawned;
        bool wasHost = _instance != null && _instance._networkManager != null && _instance._networkManager.IsServer;
        s_startedFromMenu = false; // la vuelta al menú la manejamos acá (no el aviso de cliente desconectado)
        if (_instance != null && _instance._networkManager != null && (_instance._networkManager.IsServer || _instance._networkManager.IsClient))
            _instance._networkManager.Shutdown();
        CleanupGameSession();
        bool wasNetworked = wasNetworkedEarly;
        if (playAgain && (wasHost || !wasNetworked))
        {
            if (wasNetworked) RequestHost(DesiredPlayerCount); // sin red (prueba local): solo recarga la partida
            UnityEngine.SceneManagement.SceneManager.LoadScene(GameSceneName);
        }
        else
        {
            MainMenuUI.OpenJoinOnStart = playAgain;
            UnityEngine.SceneManagement.SceneManager.LoadScene(MenuSceneName);
        }
    }

    /// <summary>Revancha (cliente): sale de la partida y se vuelve a conectar al mismo host cuando éste recrea la sala.</summary>
    public static void RejoinForRematch()
    {
        s_startedFromMenu = false;
        if (_instance != null && _instance._networkManager != null && _instance._networkManager.IsClient)
            _instance._networkManager.Shutdown();
        CleanupGameSession();
        RequestJoin(s_joinAddress, s_joinPort);
        s_joinDelay = 1.5f;      // darle tiempo al host a reabrir la sala
        s_rematchRetries = 6;    // y si aún no está, reintentar
        UnityEngine.SceneManagement.SceneManager.LoadScene(GameSceneName);
    }

    private System.Collections.IEnumerator RetryJoinAfter(float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        while (_networkManager.ShutdownInProgress) yield return null;
        s_startedFromMenu = true;
        _hidden = true;
        var transport = _networkManager.GetComponent<UnityTransport>();
        if (transport != null) transport.SetConnectionData(s_joinAddress, s_joinPort);
        _networkManager.StartClient();
    }

    /// <summary>Borra lo que sobrevive entre escenas de la partida anterior (GameManager y singletons de UI) para que la
    /// próxima partida empiece limpia con los objetos de la escena.</summary>
    public static void CleanupGameSession()
    {
        Time.timeScale = 1f;
        GameClock.Reset();
        NetworkGameBridge.ResetPauseStatics();
        DG.Tweening.DOTween.KillAll();
        GameManager.ResetStaticsForNewGame();
        if (GameManager.Instance != null) Destroy(GameManager.Instance.gameObject);
        if (UIRegistry.Instance != null) Destroy(UIRegistry.Instance.gameObject);
        if (CoinGainAnimator.Instance != null) Destroy(CoinGainAnimator.Instance.gameObject);
        if (VictoryUI.Instance != null) VictoryUI.Instance.ResetForNewGame();
    }

    /// <summary>Un cliente que entró desde el menú y quedó desconectado (sala llena, el host cerró...) vuelve al menú.</summary>
    private void HandleClientStoppedFromMenu()
    {
        if (!s_startedFromMenu) return;
        s_startedFromMenu = false;
        // Revancha: el host todavía no reabrió la sala → reintentar en vez de volver al menú
        if (s_rematchRetries > 0 && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == GameSceneName)
        {
            s_rematchRetries--;
            StartCoroutine(RetryJoinAfter(1f));
            return;
        }
        s_rematchRetries = 0;
        // En plena partida (o esperando la carga de un guardado): aviso con "Aceptar" antes de volver al menú
        var gmNow = GameManager.Instance;
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == GameSceneName && gmNow != null && !gmNow.IsGameOver && PauseMenuUI.Instance != null)
        {
            string msg = NetworkGameBridge.LastRejectReason;
            if (string.IsNullOrEmpty(msg)) msg = s_connectedOnce ? "Se perdió la conexión con el host." : "No se pudo conectar con la sala.";
            NetworkGameBridge.ResetPauseStatics(); // quita el aviso de espera/carga de detrás
            PauseMenuUI.ShowNotice(msg, BackToMenuAfterNotice);
            return;
        }
        // Si la partida ya había terminado (el host eligió "Jugar otra vez" o salió), abrir la lista de salas para reingresar
        if (GameManager.Instance != null && GameManager.Instance.IsGameOver) MainMenuUI.OpenJoinOnStart = true;
        CleanupGameSession();
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != MenuSceneName)
            UnityEngine.SceneManagement.SceneManager.LoadScene(MenuSceneName);
    }

    private static void BackToMenuAfterNotice()
    {
        CleanupGameSession();
        UnityEngine.SceneManagement.SceneManager.LoadScene(MenuSceneName);
    }

    /// <summary>Cliente: el host cerró la partida a mitad de juego → se corta la red y se avisa antes de volver al menú.</summary>
    public static void LeaveGameWithNotice(string text)
    {
        s_startedFromMenu = false;
        if (_instance != null && _instance._networkManager != null && _instance._networkManager.IsClient)
            _instance._networkManager.Shutdown();
        NetworkGameBridge.ResetPauseStatics();
        PauseMenuUI.ShowNotice(text, BackToMenuAfterNotice);
    }

    /// <summary>Este cliente llegó a conectarse al host (para distinguir "se perdió la conexión" de "no se pudo conectar").</summary>
    private static bool s_connectedOnce;

    public static string DefaultAddress => LoopbackAddress;

    // ---------------- Duración del turno (host) ----------------
    public const int MinTurnMinutes = 1, MaxTurnMinutes = 10;
    public static int TurnMinutes
    {
        get => Mathf.Clamp(PlayerPrefs.GetInt("TurnMinutes", 5), MinTurnMinutes, MaxTurnMinutes);
        set { PlayerPrefs.SetInt("TurnMinutes", Mathf.Clamp(value, MinTurnMinutes, MaxTurnMinutes)); PlayerPrefs.Save(); }
    }

    // ---------------- Nombre del jugador ----------------
    public const int MaxNameLength = 14;
    private const string NamePrefKey = "PlayerName";

    /// <summary>Nombre que el jugador escribió en el menú (se recuerda entre sesiones). Por defecto, el usuario de Windows.</summary>
    public static string PlayerName
    {
        get
        {
            string n = PlayerPrefs.GetString(NamePrefKey, "");
            if (string.IsNullOrWhiteSpace(n)) { try { n = System.Environment.UserName; } catch { n = ""; } }
            n = NetworkGameBridge.CleanName(n);
            return string.IsNullOrEmpty(n) ? "Jugador" : n;
        }
        set
        {
            PlayerPrefs.SetString(NamePrefKey, NetworkGameBridge.CleanName(value));
            PlayerPrefs.Save();
        }
    }

    private void OnEnable() { UnityEngine.SceneManagement.SceneManager.sceneLoaded += HandleSceneLoaded; }
    private void OnDisable() { UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded; }

    private void HandleSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (scene.name != GameSceneName || s_pending == PendingStart.None || _networkManager == null) return;
        var what = s_pending;
        s_pending = PendingStart.None;
        _hidden = true; // se arrancó desde el menú: no mostrar los botones de prueba
        s_startedFromMenu = true;
        StartCoroutine(StartNextFrames(what));
    }

    /// <summary>Espera a que la escena termine de inicializarse (GameManager, tablero...) antes de arrancar la red.</summary>
    private System.Collections.IEnumerator StartNextFrames(PendingStart what)
    {
        yield return null;
        yield return null;
        while (_networkManager.ShutdownInProgress) yield return null; // "Jugar otra vez": la red anterior terminando de cerrarse
        if (what == PendingStart.Join && s_joinDelay > 0f)
        {
            yield return new WaitForSecondsRealtime(s_joinDelay);
            s_joinDelay = 0f;
        }
        s_connectedOnce = false;
        var transport = _networkManager.GetComponent<UnityTransport>();
        if (what == PendingStart.Host)
        {
            if (transport != null) transport.SetConnectionData(LoopbackAddress, LoopbackPort, "0.0.0.0"); // escucha en todas las interfaces (LAN)
            bool ok = _networkManager.StartHost();
            yield return new WaitForSecondsRealtime(0.5f);
            if (!ok || !_networkManager.IsServer) // p. ej. el puerto ya está en uso (otra sala abierta en esta PC): volver al menú
            {
                Debug.LogWarning("[NetworkBootstrap] No se pudo abrir la sala: se vuelve al menú");
                MainMenuUI.Notice = "No se pudo abrir la sala: el puerto ya está en uso.\nCierra la otra sala abierta en esta PC y vuelve a intentarlo.";
                s_startedFromMenu = false;
                if (_networkManager.IsListening) _networkManager.Shutdown();
                CleanupGameSession();
                UnityEngine.SceneManagement.SceneManager.LoadScene(MenuSceneName);
            }
        }
        else
        {
            if (transport != null) transport.SetConnectionData(s_joinAddress, s_joinPort);
            _networkManager.StartClient();
        }
    }

    private NetworkManager _networkManager;
    private GameObject _bridgePrefabAsset;
    private bool _hidden = false;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        if (_instance != null) return;

        var go = new GameObject("NetworkBootstrap (prototipo red local)");
        _instance = go.AddComponent<NetworkBootstrap>();
        DontDestroyOnLoad(go);
    }

    private void Awake()
    {
        _bridgePrefabAsset = Resources.Load<GameObject>(BridgePrefabResourceName);
        if (_bridgePrefabAsset == null)
        {
            Debug.LogError($"[NetworkBootstrap] No se encontró 'Assets/Resources/{BridgePrefabResourceName}.prefab'. " +
                "Creá ese prefab (GameObject con NetworkObject + NetworkGameBridge) antes de usar el prototipo de red.");
            return;
        }

        if (NetworkManager.Singleton != null)
        {
            _networkManager = NetworkManager.Singleton;
        }
        else
        {
            // NetworkManager no admite estar anidado bajo otro GameObject: debe ser raíz.
            var nmGO = new GameObject("NetworkManager");
            DontDestroyOnLoad(nmGO);
            _networkManager = nmGO.AddComponent<NetworkManager>();

            var transport = nmGO.AddComponent<UnityTransport>();
            transport.SetConnectionData(LoopbackAddress, LoopbackPort);

            // Creado por código (sin pasar por el Inspector), NetworkConfig puede llegar
            // nulo hasta que se le asigna explícitamente.
            if (_networkManager.NetworkConfig == null)
            {
                _networkManager.NetworkConfig = new NetworkConfig();
            }
            _networkManager.NetworkConfig.NetworkTransport = transport;
        }

        _networkManager.AddNetworkPrefab(_bridgePrefabAsset);

        _networkManager.OnServerStarted += HandleServerStarted;
        _networkManager.OnClientConnectedCallback += id =>
        {
            if (_networkManager != null && !_networkManager.IsServer && id == _networkManager.LocalClientId) { s_rematchRetries = 0; s_connectedOnce = true; } // ya conectado
        };
        // Una vez ocultos (se jugó desde el menú) los botones de prueba no vuelven: si no, aparecían un instante al salir de la partida
        _networkManager.OnClientStopped += isHost => { if (!isHost) HandleClientStoppedFromMenu(); };
        _networkManager.OnServerStopped += _ => { LanDiscovery.StopAnnouncing(); };
    }

    private void HandleServerStarted()
    {
        var instance = Instantiate(_bridgePrefabAsset);
        instance.GetComponent<NetworkObject>().Spawn();
    }

    private void OnGUI()
    {
        if (_networkManager == null) return;
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu") return; // el menú principal tiene su propia interfaz
        if (_networkManager.IsServer || _networkManager.IsClient)
        {
            _hidden = true;

            var bridge = NetworkGameBridge.Instance;
            if (_networkManager.IsServer)
            {
                // Solo el servidor conoce el conteo REAL de conectados (clientIdToPlayerIndex
                // vive únicamente ahí). Mostrarlo acá con el conteo; en el cliente esto
                // siempre habría leído 0 (su propio diccionario, vacío) y el mensaje nunca
                // desaparecía.
                if (bridge != null && !bridge.IsLoadMode && !bridge.GameRunning && bridge.ConnectedPlayerCount < bridge.ExpectedPlayerCount)
                {
                    NetworkGameBridge.DrawCenterMessage(
                        $"Esperando a que se unan los jugadores ({bridge.ConnectedPlayerCount}/{bridge.ExpectedPlayerCount})");
                }
            }
            else
            {
                // Cliente puro: no hay conteo confiable que mostrar acá. Solo un mensaje
                // genérico hasta que el servidor le asigne su índice de jugador (a partir
                // de ahí, NetworkGameBridge se encarga de los mensajes de espera).
                if (bridge == null || bridge.LocalPlayerIndex < 0)
                {
                    NetworkGameBridge.DrawCenterMessage("Conectando...");
                }
            }
        }
        if (_hidden) return;

        GUI.Box(new Rect(10, 10, 260, 150), "Four Souls - Prototipo de red (loopback)");

        GUI.Label(new Rect(20, 35, 240, 20), $"Jugadores (solo lo elige quien hostea): {DesiredPlayerCount}");
        for (int i = 2; i <= 4; i++)
        {
            int captured = i;
            var rect = new Rect(20 + (i - 2) * 60, 58, 50, 25);
            GUI.enabled = DesiredPlayerCount != captured;
            if (GUI.Button(rect, captured.ToString()))
            {
                DesiredPlayerCount = captured;
            }
        }
        GUI.enabled = true;

        if (GUI.Button(new Rect(20, 95, 110, 30), "Host"))
        {
            _networkManager.StartHost();
        }
        if (GUI.Button(new Rect(140, 95, 110, 30), "Join 127.0.0.1"))
        {
            _networkManager.StartClient();
        }
        GUI.Label(new Rect(20, 130, 240, 20), $"Puerto: {LoopbackPort} (solo esta máquina)");
    }
}
