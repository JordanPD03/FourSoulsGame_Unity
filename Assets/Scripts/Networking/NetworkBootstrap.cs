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
    private const string GameSceneName = "MainScene";

    /// <summary>Menú → "Crear sala": al cargar la partida se inicia como host con esa cantidad de jugadores.</summary>
    public static void RequestHost(int players)
    {
        DesiredPlayerCount = Mathf.Clamp(players, 2, 4);
        s_pending = PendingStart.Host;
    }

    /// <summary>Menú → "Unirse": al cargar la partida se conecta a esa dirección.</summary>
    public static void RequestJoin(string address)
    {
        s_joinAddress = string.IsNullOrWhiteSpace(address) ? LoopbackAddress : address.Trim();
        s_pending = PendingStart.Join;
    }

    public static string DefaultAddress => LoopbackAddress;

    private void OnEnable() { UnityEngine.SceneManagement.SceneManager.sceneLoaded += HandleSceneLoaded; }
    private void OnDisable() { UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded; }

    private void HandleSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (scene.name != GameSceneName || s_pending == PendingStart.None || _networkManager == null) return;
        var what = s_pending;
        s_pending = PendingStart.None;
        _hidden = true; // se arrancó desde el menú: no mostrar los botones de prueba
        StartCoroutine(StartNextFrames(what));
    }

    /// <summary>Espera a que la escena termine de inicializarse (GameManager, tablero...) antes de arrancar la red.</summary>
    private System.Collections.IEnumerator StartNextFrames(PendingStart what)
    {
        yield return null;
        yield return null;
        var transport = _networkManager.GetComponent<UnityTransport>();
        if (what == PendingStart.Host)
        {
            if (transport != null) transport.SetConnectionData(LoopbackAddress, LoopbackPort, "0.0.0.0"); // escucha en todas las interfaces (LAN)
            _networkManager.StartHost();
        }
        else
        {
            if (transport != null) transport.SetConnectionData(s_joinAddress, LoopbackPort);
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
        _networkManager.OnClientStopped += _ => _hidden = false;
        _networkManager.OnServerStopped += _ => _hidden = false;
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
                if (bridge != null && bridge.ConnectedPlayerCount < bridge.ExpectedPlayerCount)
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
