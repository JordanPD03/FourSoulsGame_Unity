using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Unity.Netcode;

/// <summary>
/// Puente de red para el prototipo de loopback (ver plan en /Users/.../plans, sesión de red local).
///
/// Diseño: el servidor/host sigue jugando exactamente como en modo local/hotseat
/// (GameManager no se reescribe). Los clientes NO simulan el juego por su cuenta,
/// con una única excepción intencional: el setup inicial (mazos ya mezclados +
/// personajes ya elegidos por el host se sincronizan una sola vez, y cada cliente
/// corre su propio GameManager.ContinueGameSetup() de forma determinista) para que
/// la tienda y los slots de monstruos se instancien visualmente igual que en el host,
/// sin tener que reconstruir esa lógica de instanciación aquí.
///
/// A partir de ahí (turnos, compras, cartas, combate) el servidor ejecuta la acción
/// real y este puente refleja el resultado a cada cliente reutilizando los eventos
/// públicos que ya expone GameManager (Network_Mirror*), en vez de que cada cliente
/// vuelva a ejecutar la lógica por su cuenta.
///
/// Fuera de alcance de este prototipo: si un descarte viene de la penalización de
/// muerte o del límite de mano (se descarta directo desde la mano, sin pasar por
/// "jugar"), el cliente dueño de esa mano no la actualiza (la pila de descarte SÍ se
/// ve bien; el índice puntual en esa mano puede quedar desalineado); activar
/// habilidades de ítems activos (tampoco está conectado a ninguna UI en modo local);
/// juego por internet real (solo loopback/LAN).
/// </summary>
public partial class NetworkGameBridge : NetworkBehaviour
{
    public static NetworkGameBridge Instance { get; private set; }

    // Servidor: qué cliente controla a qué índice de jugador
    private readonly Dictionary<ulong, int> clientIdToPlayerIndex = new Dictionary<ulong, int>();
    private int nextPlayerIndexToAssign = 0;

    // Cliente: mi propio índice de jugador (-1 hasta que el servidor lo asigne)
    public int LocalPlayerIndex { get; private set; } = -1;

    // Servidor: contexto de combate activo, para poder enviar snapshots de vida del monstruo
    private PlayerData _serverCombatPlayer;
    private MonsterSlot _serverCombatSlot;
    private int _lastKnownMonsterHealth = int.MinValue;

    // Servidor: caché del último payload de setup, por si un cliente se une tarde
    private bool _setupBroadcasted = false;
    private int[] _cachedCharacters;
    private int[] _cachedLootIds;
    private int[] _cachedTreasureIds;
    private int[] _cachedMonsterIds;
    private int[] _cachedRoomIds;

    // Cliente: registro cardId -> CardDataSO, para reconstruir CardData desde IDs
    private Dictionary<int, CardDataSO> _cardRegistry;

    // Servidor: selección de personajes por jugador (ver ServerCharacterSelectionFlow)
    private bool _characterSelectionStarted = false;
    private readonly Dictionary<int, CharacterType> _submittedCharacterChoices = new Dictionary<int, CharacterType>();

    // Progreso de conexión, expuesto para que NetworkBootstrap pueda mostrar "X/Y jugadores".
    public int ConnectedPlayerCount => clientIdToPlayerIndex.Count;
    public int ExpectedPlayerCount => NetworkBootstrap.DesiredPlayerCount;

    // Cliente: si ya mandé mi elección de personaje pero todavía faltan otros jugadores.
    private bool _awaitingOtherPlayersCharacterChoice = false;
    private bool _setupBroadcastReceived;
    private int _edenItemId = -1, _cachedEdenItemId = -1;
    private int[] _cachedBonusSoulIds = new int[0];
    private int _edenPickAnswer = -2; // -2 = sin respuesta

    private void Awake()
    {
        Instance = this;
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        if (IsServer)
        {
            NetworkManager.OnClientConnectedCallback += HandleClientConnected;
            NetworkManager.OnClientDisconnectCallback += Server_HandleClientDisconnectedRematch;
            NetworkManager.OnClientDisconnectCallback += Server_HandleClientDisconnectedInGame;
            Server_ReadPendingLoad();

            var gm = GameManager.Instance;
            if (gm != null)
            {
                // Necesario DURANTE el setup (se dispara dentro de ContinueGameSetup para
                // capturar el orden de los mazos). El resto de los mirrors de partida en
                // curso se suscriben recién cuando el setup termina (ver
                // ServerCharacterSelectionFlow) — si se suscribieran ya, los robos de mano
                // inicial (SetupStartingResources) se reflejarían DOS VECES al cliente: una
                // por el mirror y otra porque el cliente corre su propio ContinueGameSetup().
                gm.OnReadyForNetworkSync += Server_OnReadyForNetworkSync;

                // Recortar a la cantidad de jugadores elegida en NetworkBootstrap antes de
                // arrancar nada (afecta cuántos índices de jugador hay para asignar).
                gm.TrimPlayersTo(_loadSnap != null ? _loadSnap.players.Count : NetworkBootstrap.DesiredPlayerCount);
                gm.SetTurnDuration(NetworkBootstrap.TurnMinutes * 60f); // la duración elegida por el host en el menú
                // En red, esto ya no dispara CharacterSelectionUI (ver GameManager.InitializeGame).
                gm.InitializeGame();
            }

            if (_loadSnap != null) Server_BeginLoadMode(); // partida guardada: cada uno vuelve a su asiento (por el ID de su PC)
            else
            {
                // El host siempre es el primer jugador
                AssignPlayerIndex(NetworkManager.ServerClientId);
                Server_RegisterMachine(NetworkManager.ServerClientId, SaveFiles.MachineId);
                Server_RegisterName(NetworkManager.ServerClientId, NetworkBootstrap.PlayerName);
            }
        }
        else
        {
            RegisterMachineServerRpc(SaveFiles.MachineId); // el servidor reconoce esta PC (guardados / reconexión)
            RegisterNameServerRpc(NetworkBootstrap.PlayerName); // el nombre que escribió en el menú
        }
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer && NetworkManager != null)
        {
            NetworkManager.OnClientConnectedCallback -= HandleClientConnected;
            NetworkManager.OnClientDisconnectCallback -= Server_HandleClientDisconnectedRematch;
            NetworkManager.OnClientDisconnectCallback -= Server_HandleClientDisconnectedInGame;
        }
        UnsubscribeAllMirrors();
        base.OnNetworkDespawn();
    }

    private float _phaseBeatAt;

    private void Update()
    {
        // Latido de la fase: el aviso de cambio de fase del arranque de la partida podía llegar antes de que el cliente terminara
        // su setup (que la pisaba con "Robo"): el jugador del turno quedaba en Robo y no podía jugar cartas ni activar objetos.
        if (IsServer && IsSpawned && _gameRunning && GameManager.Instance != null && Time.unscaledTime >= _phaseBeatAt)
        {
            _phaseBeatAt = Time.unscaledTime + 1f;
            PhaseBeatClientRpc((int)GameManager.Instance.GetCurrentPhase());
        }

        // Terminar el turno con su tecla (Espacio por defecto; configurable en Opciones → Controles), si es el mío.
        if (KeyBindings.Down(KeyBindings.Action.EndTurn) && !ChatUI.IsTyping && !GameClock.Paused && !PauseMenuUI.IsOpen && NetworkPrototypeHelper.IsMyTurn() && GameManager.Instance != null && !GameManager.Instance.WarnIfAttackBlocksEndTurn())
        {
            if (NetworkPrototypeHelper.IsRemoteClient)
            {
                RequestEndTurnServerRpc();
            }
            else if (GameManager.Instance != null && !GameManager.Instance.IsTurnEndBlockedByActivity())
            {
                GameManager.Instance.EndCurrentTurn();
            }
        }

        // Selección de objetivo remota pendiente (p.ej. una bomba jugada por un cliente): si el
        // jugador cancela localmente (Escape/click derecho, ver TargetingManager.CancelTargeting),
        // el servidor nunca se entera porque ese método no notifica cancelación, solo elección.
        // Sin este timeout, _pendingTargetPlay quedaría trabado para siempre y bloquearía
        // cualquier otra carta con objetivo por el resto de la partida.
        if (IsServer && _pendingTargetPlay != null)
        {
            _pendingTargetPlay.elapsedSeconds += GameClock.DeltaTime;
            if (_pendingTargetPlay.elapsedSeconds > PendingTargetPlayTimeoutSeconds)
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] Selección de objetivo pendiente (jugador {_pendingTargetPlay.playerIndex}) expiró sin respuesta (probable cancelación local); se libera para no bloquear futuras jugadas.");
                _pendingTargetPlay = null;
                EndTargetingAnnounce();
            }
        }

        // Mismo motivo que _pendingTargetPlay de arriba, pero para la activación de un objeto
        // activo con objetivo: si el cliente cancela el targeting localmente, el servidor nunca
        // se entera.
        if (IsServer && _pendingItemActivation != null)
        {
            _pendingItemActivation.elapsedSeconds += GameClock.DeltaTime;
            if (_pendingItemActivation.elapsedSeconds > PendingItemActivationTimeoutSeconds)
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] Activación de objeto pendiente (jugador {_pendingItemActivation.playerIndex}) expiró sin respuesta (probable cancelación local); se libera.");
                _pendingItemActivation = null;
                EndTargetingAnnounce();
            }
        }

        // Mismo motivo que _pendingItemActivation de arriba, pero para una habilidad específica
        // de un objeto multi-habilidad (ej: The Bone).
        if (IsServer && _pendingAbilityActivation != null)
        {
            _pendingAbilityActivation.elapsedSeconds += GameClock.DeltaTime;
            if (_pendingAbilityActivation.elapsedSeconds > PendingItemActivationTimeoutSeconds)
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] Activación de habilidad pendiente (jugador {_pendingAbilityActivation.playerIndex}) expiró sin respuesta (probable cancelación local); se libera.");
                _pendingAbilityActivation = null;
                EndTargetingAnnounce();
            }
        }

        // Mismo problema que con _pendingTargetPlay: si el cliente remoto cancela localmente
        // (no hay tecla de cancelar acá todavía, pero por si acaso / desconexión), el servidor
        // se quedaría con awaitingDeckOverlayPlacement=true para siempre, bloqueando cualquier
        // otro ataque al mazo de monstruos por el resto de la partida.
        if (IsServer && _pendingDeckOverlay != null)
        {
            _pendingDeckOverlay.elapsedSeconds += GameClock.DeltaTime;
            if (_pendingDeckOverlay.elapsedSeconds > PendingDeckOverlayTimeoutSeconds)
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] Colocación de overlay del mazo de monstruos expiró sin respuesta; se libera para no bloquear futuros ataques al mazo.");
                _pendingDeckOverlay = null;
                GameManager.Instance?.ClearLocalDeckOverlayPendingUIOnly();
            }
        }

        // Vida de los monstruos FUERA de combate (bombas, efectos de objetos...): el sondeo de abajo solo vigila el
        // slot en combate y el resto llegaba a los clientes recién al final del turno.
        if (IsServer) PollMonsterHealthOutsideCombat();

        // Vida del monstruo en combate: no hay evento dedicado en GameManager, así que
        // el servidor vigila el cambio y lo transmite cuando ocurre.
        if (!IsServer || _serverCombatSlot == null) return;
        if (!_serverCombatSlot.HasMonster()) return;
        int currentHealth = _serverCombatSlot.GetMonsterData().health;
        if (currentHealth != _lastKnownMonsterHealth)
        {
            _lastKnownMonsterHealth = currentHealth;
            var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            int slotIndex = slots != null ? slots.IndexOf(_serverCombatSlot) : -1;
            if (slotIndex >= 0)
            {
                MonsterHealthSnapshotClientRpc(slotIndex, currentHealth);
            }
        }
    }

    // ============================================================
    // Conexión y asignación de jugador
    // ============================================================

    private readonly Dictionary<MonsterSlot, KeyValuePair<CardData, int>> _polledMonsterHealth = new Dictionary<MonsterSlot, KeyValuePair<CardData, int>>();
    private float _nextMonsterHealthPoll;

    private void PollMonsterHealthOutsideCombat()
    {
        if (Time.unscaledTime < _nextMonsterHealthPoll) return;
        _nextMonsterHealthPoll = Time.unscaledTime + 0.15f;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return;
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (slot == null) continue;
            if (!slot.HasMonster()) { _polledMonsterHealth.Remove(slot); continue; }
            var data = slot.GetMonsterData();
            if (data == null) continue;
            bool known = _polledMonsterHealth.TryGetValue(slot, out var last);
            _polledMonsterHealth[slot] = new KeyValuePair<CardData, int>(data, data.health);
            // Mismo monstruo con otra vida (y no es el del combate, que ya sincroniza el sondeo de abajo)
            if (known && ReferenceEquals(last.Key, data) && last.Value != data.health && slot != _serverCombatSlot)
                MonsterHealthSnapshotClientRpc(i, data.health);
        }
    }

    private void HandleClientConnected(ulong clientId)
    {
        // Cargando un guardado o partida ya en curso (reconexión): el asiento se decide cuando llega el ID de su PC
        if (_loadSnap != null || _gameRunning) return;
        AssignPlayerIndex(clientId);
    }

    private void AssignPlayerIndex(ulong clientId)
    {
        if (clientIdToPlayerIndex.ContainsKey(clientId)) return;
        if (_gameRunning) return; // partida en curso: solo vuelve quien se desconectó (ver Server_RegisterMachine)

        var gm = GameManager.Instance;
        int maxPlayers = gm != null ? gm.GetAllPlayers().Count : 4;
        if (nextPlayerIndexToAssign >= maxPlayers)
        {
            Debug.LogWarning($"[NetworkGameBridge] No hay slots de jugador libres para el cliente {clientId}");
            // Sala llena (o partida ya empezada): se lo desconecta; si vino desde el menú, vuelve al menú.
            if (clientId != NetworkManager.ServerClientId) NetworkManager.DisconnectClient(clientId);
            return;
        }

        int assigned = nextPlayerIndexToAssign++;
        clientIdToPlayerIndex[clientId] = assigned;
        NoteSeatMachine(clientId, assigned);
        Debug.Log($"[NetworkGameBridge][DIAG] Cliente {clientId} asignado a jugador {assigned}. Conectados: {nextPlayerIndexToAssign}/{maxPlayers} (DesiredPlayerCount={NetworkBootstrap.DesiredPlayerCount})");

        var rpcParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } };
        // maxPlayers ya refleja el recorte hecho en el servidor (TrimPlayersTo). Se manda
        // acá (temprano, apenas se conecta) para que el cliente recorte SU PROPIA lista
        // antes de que la selección de personaje (de un solo jugador) dispare
        // BoardUIManager.TrySetup() con una lista todavía sin recortar — eso dejaba
        // tableros de jugadores "fantasma" superpuestos con los reales.
        AssignPlayerIndexClientRpc(assigned, maxPlayers, rpcParams);
        Server_BroadcastNames(); // el recién llegado recibe los nombres de los que ya estaban

        // Si el setup ya se transmitió (el cliente se unió tarde), reenviárselo ahora.
        if (_setupBroadcasted)
        {
            SendInitialSetupToClient(clientId);
        }

        // Ni bien se llenaron todos los cupos de jugador, arrancar la selección de
        // personajes (cada uno elige el suyo desde su propia pantalla).
        if (!_characterSelectionStarted && nextPlayerIndexToAssign >= maxPlayers)
        {
            _characterSelectionStarted = true;
            StartCoroutine(ServerCharacterSelectionFlow());
        }
    }

    /// <summary>
    /// Le avisa a todos los clientes (incluido el host) que corran su PROPIA selección de
    /// personaje local, y espera a que todos respondan antes de continuar con el setup
    /// real (mazos, tienda, slots, manos, primer turno).
    /// </summary>
    private System.Collections.IEnumerator ServerCharacterSelectionFlow()
    {
        var gm = GameManager.Instance;
        var players = gm.GetAllPlayers();
        Debug.Log($"[NetworkGameBridge][DIAG] ServerCharacterSelectionFlow arrancó. Se esperan {players.Count} elecciones.");

        // Repartir como un mazo real compartido: barajar TODOS los personajes disponibles una
        // sola vez acá en el servidor y entregarle a cada jugador 2 cartas ÚNICAS (nadie más
        // recibe esas mismas 2). Antes, cada cliente sorteaba sus 2 opciones de su propia copia
        // completa de availableCharacters sin saber qué les tocó a los demás — dos jugadores
        // podían terminar viendo (y hasta eligiendo) el mismo personaje.
        var csUIForDeal = CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include);
        var pool = csUIForDeal != null ? csUIForDeal.GetAvailableCharacterTypes() : new List<CharacterType>();
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        var fullPool = new List<CharacterType>(pool); // si no alcanzan para 2 únicos por jugador, se repiten de esta lista
        int neededCards = players.Count * 2;
        if (pool.Count < neededCards)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] Solo hay {pool.Count} personajes configurados para repartir 2 únicos a {players.Count} jugadores ({neededCards} necesarios); algunos jugadores van a recibir opciones repetidas.");
        }
        var dealtCharacterTypes = new int[neededCards];
        for (int i = 0; i < neededCards; i++)
        {
            if (pool.Count > 0)
            {
                dealtCharacterTypes[i] = (int)pool[0];
                pool.RemoveAt(0);
            }
            else
            {
                // Sin cartas suficientes para garantizar unicidad total: se repiten personajes del pool (antes Isaac, que podía no estar configurado)
                dealtCharacterTypes[i] = fullPool.Count > 0 ? (int)fullPool[i % fullPool.Count] : (int)CharacterType.Isaac;
            }
        }
        Debug.Log($"[NetworkGameBridge][DIAG] Mazo repartido: [{string.Join(", ", dealtCharacterTypes.Select(t => (CharacterType)t))}]");

        if (GameManager.Instance != null) CharacterVariantClientRpc(GameManager.Instance.RollCharacterVariant()); // Eden: el mismo frente al azar para todos
        StartLocalCharacterSelectionClientRpc(dealtCharacterTypes);

        yield return new WaitUntil(() =>
        {
            bool done = _submittedCharacterChoices.Count >= players.Count;
            return done;
        });

        Debug.Log($"[NetworkGameBridge][DIAG] Todas las elecciones llegaron ({_submittedCharacterChoices.Count}/{players.Count}). Continuando setup.");

        var finalChoices = new List<CharacterType>();
        for (int i = 0; i < players.Count; i++)
        {
            finalChoices.Add(_submittedCharacterChoices.TryGetValue(i, out var c) ? c : CharacterType.Isaac);
        }

        // Tirada de dados para el orden de turnos (animación en todos); los asientos quedan en ese orden
        Server_BroadcastNames();
        CharacterSelectionUI.Instance?.HideSelectionPanel();
        HideSelectionPanelClientRpc();
        yield return Server_TurnOrderIntro(finalChoices);

        gm.ApplyNetworkedCharacterSelections(finalChoices);

        // Eden elige su objeto inicial AHORA, todavía en la fase de selección de personaje (nadie ve el tablero;
        // los demás siguen con "esperando a que todos elijan su personaje").
        var edenOptions = gm.EdenPrepareOptions();
        if (edenOptions != null && edenOptions.Count > 0)
        {
            int edenIdx = gm.EdenPlayerIndex();
            _edenPickAnswer = -2;
            var ids = edenOptions.Select(c => c.cardId).ToArray();
            if (edenIdx == LocalPlayerIndex)
            {
                _awaitingOtherPlayersCharacterChoice = false;
                CardDecisionPromptUI.Instance?.ShowEdenReveal(edenOptions, i => _edenPickAnswer = i);
            }
            else
            {
                var cid = GetClientIdForPlayerIndex(edenIdx);
                if (cid.HasValue) EdenRevealClientRpc(ids, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { cid.Value } } });
                else _edenPickAnswer = -1;
            }
            float edenDeadline = Time.realtimeSinceStartup + GameClock.NoLimit; // Eden elige sin tiempo
            while (_edenPickAnswer == -2 && Time.realtimeSinceStartup < edenDeadline) yield return null;
            if (edenIdx == LocalPlayerIndex) { CardDecisionPromptUI.Instance?.Hide(); _awaitingOtherPlayersCharacterChoice = true; }
            else EdenRevealCloseClientRpc();
            _edenItemId = gm.EdenApplyChoice(edenOptions, _edenPickAnswer); // sin respuesta a tiempo: al azar
        }

        // Refrescar el tablero del host con los personajes finales de TODOS los jugadores
        // (hasta ahora, la selección local de cada uno solo conocía la suya propia).
        FindFirstObjectByType<BoardUIManager>()?.TrySetup();
        CharacterSelectionUI.Instance?.HideSelectionPanel();
        _awaitingOtherPlayersCharacterChoice = false;
        gm.ContinueGameSetup();
        // Presentación de almas globales: el reparto y el primer turno ocurren al terminar; recién ahí se sigue
        while (gm.SetupIntroRunning) yield return null;

        // ContinueGameSetup() arma la mano inicial con RebuildCurrentPlayerHandUI(), que
        // NUNCA vincula (BindToPlayer) el componente de mano a nadie — en hotseat esto no
        // se notaba porque cada cambio de turno la volvía a vincular automáticamente
        // (simulateLocalHandFollowsCurrentTurn), pero en red eso está desactivado para
        // siempre. Sin este vínculo, PlayerHandUI.IsBoundPlayer() nunca coincide con el
        // host, así que las cartas jugadas nunca se encuentran para sacarlas visualmente.
        if (LocalPlayerIndex >= 0)
        {
            var hostPlayer = gm.GetPlayer(LocalPlayerIndex);
            if (hostPlayer != null) gm.RebuildHandUIForPlayer(hostPlayer);
        }

        // Recién ahora (setup terminado) empezar a reflejar la partida en curso a los
        // clientes. Si esto se suscribiera antes, los robos de la mano inicial se
        // reflejarían dos veces (una por el mirror, otra porque el cliente corrió su
        // propio ContinueGameSetup de forma independiente y determinista).
        SubscribeGameplayMirrors();
        StartCoroutine(Server_ResendLootStatesSoon()); // el primer turno empezó antes de suscribirse: sin esto el cliente no veía sus ataques (espada) ni otros bufos de ese turno
        StartCoroutine(Server_AutosaveWhenIdle()); // primer guardado de la partida (el primer turno empezó antes de suscribirse)
        SendChatHistory(); // el registro del reparto inicial (habitación, primer turno...) no pasaba por los mirrors: se manda entero
    }

    /// <summary>
    /// Corre en TODOS los clientes (incluido el host, vía esta misma ClientRpc): cada
    /// instancia usa la CharacterSelectionUI real de la escena, pero con una lista de un
    /// solo jugador (el que este cliente controla), para que cada uno elija desde su
    /// propia pantalla reutilizando la UI existente (arte de cartas, timer, etc.).
    /// </summary>
    [ClientRpc]
    private void CharacterVariantClientRpc(int variant)
    {
        if (IsServer) return;
        if (GameManager.Instance != null) GameManager.Instance.SetCharacterVariant(variant);
    }

    [ClientRpc]
    private void StartLocalCharacterSelectionClientRpc(int[] dealtCharacterTypes)
    {
        if (LocalPlayerIndex < 0) return;
        var gm = GameManager.Instance;
        var myPlayer = gm != null ? gm.GetPlayer(LocalPlayerIndex) : null;
        var csUI = CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include);
        if (myPlayer == null || csUI == null)
        {
            Debug.LogError("[NetworkGameBridge] No se pudo iniciar la selección de personaje local (falta PlayerData o CharacterSelectionUI)");
            return;
        }

        // Extraer, de la repartición completa (2 por jugador, misma orden que gm.GetAllPlayers()),
        // solo las 2 cartas que le tocaron a ESTE jugador — el resto ya se le repartió a otros.
        int baseIdx = LocalPlayerIndex * 2;
        if (dealtCharacterTypes != null && baseIdx + 1 < dealtCharacterTypes.Length)
        {
            var so1 = csUI.ResolveCharacterSO((CharacterType)dealtCharacterTypes[baseIdx]);
            var so2 = csUI.ResolveCharacterSO((CharacterType)dealtCharacterTypes[baseIdx + 1]);
            var myOptions = new List<CharacterDataSO>();
            if (so1 != null) myOptions.Add(so1);
            if (so2 != null) myOptions.Add(so2);
            if (myOptions.Count == 2)
            {
                csUI.SetDealtOptions(myOptions);
            }
            else
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] No se pudieron resolver las 2 cartas repartidas ({(CharacterType)dealtCharacterTypes[baseIdx]}, {(CharacterType)dealtCharacterTypes[baseIdx + 1]}) a CharacterDataSO local; se sorteará localmente como fallback (puede repetirse con otro jugador).");
            }
        }

        csUI.gameObject.SetActive(true);
        var singlePlayerList = new List<PlayerData> { myPlayer };
        csUI.StartCharacterSelection(singlePlayerList, () =>
        {
            if (IsServer)
            {
                // El host ES el servidor: registrar la elección directamente en vez de
                // auto-invocarse su propio [ServerRpc] (evita cualquier ambigüedad sobre
                // cómo se comporta Netcode cuando el servidor se llama a sí mismo un RPC;
                // sin esto, el setup podía arrancar sin esperar a los demás jugadores).
                // Cada cliente elige en su propia pantalla, sin ver qué eligieron los demás
                // (StartCharacterSelection solo conoce SU jugador), así que dos personas podían
                // terminar con el mismo personaje. El servidor es la única parte que ve todas
                // las elecciones a la vez, así que es quien tiene que resolver el choque.
                var finalType = ResolveAvailableCharacter(LocalPlayerIndex, myPlayer.character);
                _submittedCharacterChoices[LocalPlayerIndex] = finalType;
                if (finalType != myPlayer.character)
                {
                    myPlayer.character = finalType;
                    csUI.ShowWaitingForOthersMessage($"Ese personaje ya fue elegido por otro jugador. Se te asignó {finalType} en su lugar. Esperando a los demás...");
                    _awaitingOtherPlayersCharacterChoice = true;
                    return;
                }
                Debug.Log($"[NetworkGameBridge][DIAG] Host (jugador {LocalPlayerIndex}) eligió {myPlayer.character} (directo, sin RPC). Total: {_submittedCharacterChoices.Count}");
            }
            else
            {
                SubmitCharacterChoiceServerRpc((int)myPlayer.character);
            }
            // Ya elegí; mostrar un mensaje de espera. Se intenta reutilizar el texto/estilo
            // propio de esta pantalla (ShowWaitingForOthersMessage), y ADEMÁS se activa un
            // overlay propio (ver OnGUI) que no depende de que ese panel se comporte bien —
            // así el mensaje se ve seguro, pase lo que pase con el panel original.
            csUI.ShowWaitingForOthersMessage();
            _awaitingOtherPlayersCharacterChoice = true;
        });
    }

    [ClientRpc]
    private void EdenRevealClientRpc(int[] cardIds, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var opts = new List<CardData>();
        foreach (var id in cardIds) { var c = ResolveCard(id); if (c != null) opts.Add(c); }
        _awaitingOtherPlayersCharacterChoice = false; // que el mensaje de espera no tape la elección
        CardDecisionPromptUI.Instance?.ShowEdenReveal(opts, i =>
        {
            CardDecisionPromptUI.Instance?.Hide();
            _awaitingOtherPlayersCharacterChoice = true;
            EdenPickServerRpc(i);
        });
    }

    [ClientRpc]
    private void EdenRevealCloseClientRpc()
    {
        if (IsServer) return;
        // por si se agotó el tiempo sin elegir: cierra la pantalla de Eden y vuelve la espera
        if (LocalPlayerIndex >= 0 && GameManager.Instance.EdenPlayerIndex() == LocalPlayerIndex) { CardDecisionPromptUI.Instance?.Hide(); _awaitingOtherPlayersCharacterChoice = true; }
    }

    [ServerRpc(RequireOwnership = false)]
    private void EdenPickServerRpc(int index, ServerRpcParams rpcParams = default)
    {
        if (!clientIdToPlayerIndex.TryGetValue(rpcParams.Receive.SenderClientId, out var idx)) return;
        if (idx != GameManager.Instance.EdenPlayerIndex()) return; // solo Eden puede responder
        _edenPickAnswer = index;
    }

    [ServerRpc(RequireOwnership = false)]
    public void SubmitCharacterChoiceServerRpc(int characterType, ServerRpcParams rpcParams = default)
    {
        if (!clientIdToPlayerIndex.TryGetValue(rpcParams.Receive.SenderClientId, out var idx))
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] SubmitCharacterChoiceServerRpc: clientId {rpcParams.Receive.SenderClientId} no está en clientIdToPlayerIndex.");
            return;
        }
        var requested = (CharacterType)characterType;
        var finalType = ResolveAvailableCharacter(idx, requested);
        _submittedCharacterChoices[idx] = finalType;
        Debug.Log($"[NetworkGameBridge][DIAG] Jugador {idx} eligió {requested} (vía ServerRpc){(finalType != requested ? $", reasignado a {finalType} por choque" : "")}. Total: {_submittedCharacterChoices.Count}");

        if (finalType != requested)
        {
            var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { rpcParams.Receive.SenderClientId } } };
            CharacterChoiceReassignedClientRpc((int)finalType, targetParams);
        }
    }

    /// <summary>
    /// Dos clientes eligen en pantallas separadas, cada uno sin ver la elección del otro
    /// (StartCharacterSelection solo conoce a su propio jugador) — sin esto, ambos podían
    /// terminar con el mismo personaje. Si "requested" ya está tomado por OTRO jugador,
    /// devuelve el primer CharacterType del enum que todavía nadie más eligió.
    /// </summary>
    private CharacterType ResolveAvailableCharacter(int playerIdx, CharacterType requested)
    {
        string snapshot = string.Join(", ", _submittedCharacterChoices.Select(kvp => $"j{kvp.Key}={kvp.Value}"));
        Debug.Log($"[NetworkGameBridge][DIAG] ResolveAvailableCharacter: playerIdx={playerIdx}, requested={requested}, elecciones actuales=[{snapshot}]");
        bool taken = _submittedCharacterChoices.Any(kvp => kvp.Key != playerIdx && kvp.Value == requested);
        if (!taken)
        {
            Debug.Log($"[NetworkGameBridge][DIAG] ResolveAvailableCharacter: {requested} libre para j{playerIdx}.");
            return requested;
        }

        foreach (CharacterType candidate in System.Enum.GetValues(typeof(CharacterType)))
        {
            bool used = _submittedCharacterChoices.Any(kvp => kvp.Key != playerIdx && kvp.Value == candidate);
            if (!used)
            {
                Debug.Log($"[NetworkGameBridge][DIAG] ResolveAvailableCharacter: {requested} ya tomado, reasignando j{playerIdx} a {candidate}.");
                return candidate;
            }
        }
        Debug.LogWarning($"[NetworkGameBridge][DIAG] ResolveAvailableCharacter: no quedó ningún personaje libre para j{playerIdx}, se mantiene {requested} (choque sin resolver).");
        return requested; // No debería pasar: hay más personajes que jugadores posibles.
    }

    /// <summary>
    /// Avisa al cliente dueño que el personaje que eligió ya estaba tomado y el servidor le
    /// asignó otro en su lugar, para que actualice su PlayerData.character local y el mensaje
    /// en pantalla — sin esto, seguiría creyendo (y mostrando en su propio tablero) el
    /// personaje que originalmente clickeó, distinto del que realmente le quedó asignado.
    /// </summary>
    [ClientRpc]
    private void CharacterChoiceReassignedClientRpc(int characterType, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        var myPlayer = gm != null ? gm.GetPlayer(LocalPlayerIndex) : null;
        if (myPlayer == null) return;

        var finalType = (CharacterType)characterType;
        myPlayer.character = finalType;

        var csUI = CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include);
        csUI?.ShowWaitingForOthersMessage($"Ese personaje ya fue elegido por otro jugador. Se te asignó {finalType} en su lugar. Esperando a los demás...");
    }

    [ClientRpc]
    private void HideSelectionPanelClientRpc()
    {
        (CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include))?.HideSelectionPanel();
        _awaitingOtherPlayersCharacterChoice = false;
    }

    private ulong? GetClientIdForPlayerIndex(int playerIndex)
    {
        foreach (var kvp in clientIdToPlayerIndex)
        {
            if (kvp.Value == playerIndex) return kvp.Key;
        }
        return null;
    }

    [ClientRpc]
    private void AssignPlayerIndexClientRpc(int playerIndex, int playerCount, ClientRpcParams rpcParams = default)
    {
        LocalPlayerIndex = playerIndex;
        // Debug.Log($"[NetworkGameBridge] Este cliente controla al jugador índice {playerIndex} (de {playerCount})");

        // Recortar ANTES de tocar nada de UI: si esto pasa después de que la selección de
        // personaje ya disparó BoardUIManager.TrySetup() con la lista completa (4), quedan
        // displays de jugadores recortados superpuestos con los reales.
        if (!IsServer && GameManager.Instance != null)
        {
            GameManager.Instance.TrimPlayersTo(playerCount);
        }

        ApplyLocalPerspective(playerIndex);
    }

    private void ApplyLocalPerspective(int playerIndex)
    {
        // Perspectiva del tablero: mi jugador siempre en la esquina inferior-derecha.
        var boardUI = FindFirstObjectByType<BoardUIManager>();
        if (boardUI != null)
        {
            boardUI.localPlayerIndex = playerIndex;
            boardUI.RefreshLayout();
        }

        // La mano local ya no debe "seguir" al jugador de turno (comportamiento hotseat);
        // cada cliente ve siempre su propia mano.
        if (GameManager.Instance != null)
        {
            GameManager.Instance.simulateLocalHandFollowsCurrentTurn = false;
        }

        // Nota: a diferencia de una versión anterior de este prototipo, SÍ dejamos
        // CharacterSelectionUI disponible — NetworkGameBridge la reutiliza (con una lista
        // de un solo jugador) para que cada cliente elija su propio personaje con la UI
        // real, en vez de un selector improvisado. Ver StartLocalCharacterSelectionClientRpc.
    }

    // ============================================================
    // Setup inicial: mazos + personajes sincronizados una sola vez
    // ============================================================

    private void SubscribeGameplayMirrors()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        _gameRunning = true;
        gm.OnTurnStartingForSave += Server_OnTurnStartingForSave;
        gm.OnPhaseChanged += Server_OnPhaseChanged;
        gm.OnPlayerTurnChanged += Server_OnPlayerTurnChanged;
        gm.OnCardDrawn += Server_OnCardDrawn;
        gm.OnCardPlayed += Server_OnCardPlayedGeneric;
        gm.OnCardDiscarded += Server_OnCardDiscarded;
        gm.OnPlayerHealthChanged += Server_OnPlayerHealthChanged;
        gm.OnPlayerCoinsChanged += Server_OnPlayerCoinsChanged;
        gm.OnCoinTransfer += Server_OnCoinTransfer;
        gm.OnForcedAttackChanged += Server_OnForcedAttackChanged;
        gm.OnSoulStolen += Server_OnSoulStolen;
        gm.OnVoteBadges += Server_OnVoteBadges;
        gm.OnDetonatorVote += Server_OnDetonatorVote;
        gm.OnVoteProgress += Server_OnVoteProgress;
        gm.OnDeckTopToBottom += Server_OnDeckTopToBottom;
        gm.OnPurchasesChanged += Server_OnPurchasesChanged;
        gm.OnPlayerAttackChanged += Server_OnPlayerAttackChanged;
        gm.OnMonsterAttackChanged += Server_OnMonsterAttackChanged;
        gm.OnMonsterDiceChanged += Server_OnMonsterDiceChanged;
        gm.OnDamageShieldChanged += Server_OnDamageShieldChanged;
        gm.OnDeckCardsRevealed += Server_OnDeckCardsRevealed;
        gm.OnDeckPeekAnnounce += Server_OnDeckPeekAnnounce;
        gm.OnRoomChanged += Server_OnRoomChanged;
        gm.OnRoomDeckReshuffled += Server_OnRoomDeckReshuffled;
        gm.OnRoomPromptChanged += Server_OnRoomPromptChanged;
        gm.OnLootDealVisual += Server_OnLootDealVisual;
        gm.OnItemGained += Server_OnItemGained;
        gm.OnCurseFlight += Server_OnCurseFlight;
        gm.OnItemTriggerSpentChanged += Server_OnItemTriggerSpentChanged;
        gm.OnCardDecisionChanged += Server_OnCardDecisionChanged;
        gm.OnItemCountersChanged += Server_OnItemCountersChanged;
        gm.OnCoinsToItem += Server_OnCoinsToItem;
        gm.OnItemCopyChanged += Server_OnItemCopyChanged;
        SubscribeRequiem(gm);
        gm.OnItemTransferred += Server_OnItemTransferred;
        gm.OnMonsterDiscardFlight += Server_OnMonsterDiscardFlight;
        gm.OnPvpMarkerChanged += Server_OnPvpMarkerChanged;
        gm.OnSoulCollected += Server_OnSoulCollected;
        gm.OnSoulLost += Server_OnSoulLost;
        gm.OnDeathPenaltyStatus += Server_OnDeathPenaltyStatus;
        gm.OnBonusSoulWon += Server_OnBonusSoulWon;
        gm.OnBonusSoulCounterChanged += Server_OnBonusSoulCounterChanged;
        gm.OnPlayerDamaged += Server_OnPlayerDamaged;
        gm.OnPlayerDied += Server_OnPlayerDied;
        gm.OnPlayerWon += Server_OnPlayerWon;
        gm.OnCombatStarted += Server_OnCombatStarted;
        gm.OnCombatEnded += Server_OnCombatEnded;
        gm.OnShopUpdated += Server_OnShopUpdated;
        gm.OnTreasurePurchased += Server_OnTreasurePurchased;
        gm.OnDiceRolled += Server_OnDiceRolled;
        gm.OnMultiDiceRolled += Server_OnMultiDiceRolled;
        gm.OnMonsterDeckReveal += Server_OnMonsterDeckReveal;
        gm.OnRollSourcePreview += Server_OnRollSourcePreview;
        gm.OnTurnTimerUpdated += Server_OnTurnTimerUpdated;
        gm.OnTurnTimerExpired += Server_OnTurnTimerExpired;
        gm.OnMonsterSlotContentChanged += Server_OnMonsterSlotContentChanged;
        gm.OnLootDiscardSelectionBegan += Server_OnLootDiscardSelectionBegan;
        gm.OnPlayerDiscardingNotice += Server_OnPlayerDiscardingNotice;
        gm.OnItemDiscardSelectionBegan += Server_OnItemDiscardSelectionBegan;
        gm.OnLootDiscardSelectionTimedOut += Server_OnLootDiscardSelectionTimedOut;
        gm.OnItemDiscardSelectionTimedOut += Server_OnItemDiscardSelectionTimedOut;
        gm.OnTurnEndHealingApplied += Server_OnTurnEndHealingApplied;
        gm.OnDeathPenaltyLootDiscarded += Server_OnDeathPenaltyLootDiscarded;
        gm.OnDeathPenaltyItemDiscarded += Server_OnDeathPenaltyItemDiscarded;
        gm.OnItemActivated += Server_OnItemActivated;
        gm.OnTargetingStarted += Server_OnTargetingStarted;
        gm.OnChainLinkAdded += Server_OnChainLinkAdded;
        gm.OnChainWindowOpened += Server_OnChainWindowOpened;
        gm.OnChainWindowRestarted += Server_OnChainWindowRestarted;
        gm.OnChainWindowClosed += Server_OnChainWindowClosed;
        gm.OnChainLinkResolving += Server_OnChainLinkResolving;
        gm.OnChainLinkCancelled += Server_OnChainLinkCancelled;
        gm.OnChainLinkResolved += Server_OnChainLinkResolved;
        gm.OnChainClosed += Server_OnChainClosed;
        gm.OnChainRollChanged += Server_OnChainRollChanged;
        gm.OnPlayerLootStateChanged += Server_OnPlayerLootStateChanged;
        gm.OnCreditCardChanged += Server_OnCreditCardChanged;
        gm.OnItemStateChanged += Server_OnItemStateChanged;
        gm.OnCoinLossAnimation += Server_OnCoinLossAnimation;
        TargetingManager.OnTargetingUserCanceled -= Server_OnHostTargetingCanceled; // nunca dos veces
        TargetingManager.OnTargetingUserCanceled += Server_OnHostTargetingCanceled;
        gm.OnItemRecharged += Server_OnItemRecharged;
        gm.OnPassiveItemTriggered += Server_OnPassiveItemTriggered;
        gm.OnHandCardRemoved += Server_OnHandCardRemoved;
        gm.OnHandCardGained += Server_OnHandCardGained;
        gm.OnPileMoved += Server_OnPileMoved;
        gm.OnShopCurseBounce += Server_OnShopCurseBounce;
        gm.OnMonsterReturnToDeckFlight += Server_OnMonsterReturnToDeckFlight;
        gm.OnFamineCountsChanged += Server_OnFamineCountsChanged;
        gm.OnSocialGoalsChanged += Server_OnSocialGoalsChanged;
        gm.OnGameLog += Server_OnGameLog;
        gm.OnActionDenied += Server_OnActionDenied;
        gm.OnCoinsPaid += Server_OnCoinsPaid;
        gm.OnMirrorBuffChanged += Server_OnMirrorBuffChanged;
        gm.OnRoomDeniedPulse += Server_OnRoomDeniedPulse;
        gm.OnHandToHandFlight += Server_OnHandToHandFlight;
    }

    private void UnsubscribeAllMirrors()
    {
        // Evento estático: se quita SIEMPRE (si la escena ya destruyó el GameManager, antes quedaba enganchado el puente viejo
        // y al cancelar una selección en la partida siguiente tiraba NullReferenceException al mandar el RPC)
        TargetingManager.OnTargetingUserCanceled -= Server_OnHostTargetingCanceled;
        var gm = GameManager.Instance;
        if (gm == null) return;
        gm.OnReadyForNetworkSync -= Server_OnReadyForNetworkSync;
        gm.OnPhaseChanged -= Server_OnPhaseChanged;
        gm.OnPlayerTurnChanged -= Server_OnPlayerTurnChanged;
        gm.OnCardDrawn -= Server_OnCardDrawn;
        gm.OnCardPlayed -= Server_OnCardPlayedGeneric;
        gm.OnCardDiscarded -= Server_OnCardDiscarded;
        gm.OnPlayerHealthChanged -= Server_OnPlayerHealthChanged;
        gm.OnPlayerCoinsChanged -= Server_OnPlayerCoinsChanged;
        gm.OnCoinTransfer -= Server_OnCoinTransfer;
        gm.OnForcedAttackChanged -= Server_OnForcedAttackChanged;
        gm.OnSoulStolen -= Server_OnSoulStolen;
        gm.OnVoteBadges -= Server_OnVoteBadges;
        gm.OnDetonatorVote -= Server_OnDetonatorVote;
        gm.OnVoteProgress -= Server_OnVoteProgress;
        gm.OnDeckTopToBottom -= Server_OnDeckTopToBottom;
        gm.OnPurchasesChanged -= Server_OnPurchasesChanged;
        gm.OnPlayerAttackChanged -= Server_OnPlayerAttackChanged;
        gm.OnMonsterAttackChanged -= Server_OnMonsterAttackChanged;
        gm.OnMonsterDiceChanged -= Server_OnMonsterDiceChanged;
        gm.OnDamageShieldChanged -= Server_OnDamageShieldChanged;
        gm.OnDeckCardsRevealed -= Server_OnDeckCardsRevealed;
        gm.OnDeckPeekAnnounce -= Server_OnDeckPeekAnnounce;
        gm.OnRoomChanged -= Server_OnRoomChanged;
        gm.OnRoomDeckReshuffled -= Server_OnRoomDeckReshuffled;
        gm.OnRoomPromptChanged -= Server_OnRoomPromptChanged;
        gm.OnLootDealVisual -= Server_OnLootDealVisual;
        gm.OnItemGained -= Server_OnItemGained;
        gm.OnCurseFlight -= Server_OnCurseFlight;
        gm.OnItemTriggerSpentChanged -= Server_OnItemTriggerSpentChanged;
        gm.OnCardDecisionChanged -= Server_OnCardDecisionChanged;
        gm.OnItemCountersChanged -= Server_OnItemCountersChanged;
        gm.OnCoinsToItem -= Server_OnCoinsToItem;
        gm.OnItemCopyChanged -= Server_OnItemCopyChanged;
        UnsubscribeRequiem(gm);
        gm.OnItemTransferred -= Server_OnItemTransferred;
        gm.OnMonsterDiscardFlight -= Server_OnMonsterDiscardFlight;
        gm.OnPvpMarkerChanged -= Server_OnPvpMarkerChanged;
        gm.OnSoulCollected -= Server_OnSoulCollected;
        gm.OnSoulLost -= Server_OnSoulLost;
        gm.OnDeathPenaltyStatus -= Server_OnDeathPenaltyStatus;
        gm.OnBonusSoulWon -= Server_OnBonusSoulWon;
        gm.OnBonusSoulCounterChanged -= Server_OnBonusSoulCounterChanged;
        gm.OnPlayerDamaged -= Server_OnPlayerDamaged;
        gm.OnPlayerDied -= Server_OnPlayerDied;
        gm.OnPlayerWon -= Server_OnPlayerWon;
        gm.OnCombatStarted -= Server_OnCombatStarted;
        gm.OnCombatEnded -= Server_OnCombatEnded;
        gm.OnShopUpdated -= Server_OnShopUpdated;
        gm.OnTreasurePurchased -= Server_OnTreasurePurchased;
        gm.OnDiceRolled -= Server_OnDiceRolled;
        gm.OnMultiDiceRolled -= Server_OnMultiDiceRolled;
        gm.OnMonsterDeckReveal -= Server_OnMonsterDeckReveal;
        gm.OnRollSourcePreview -= Server_OnRollSourcePreview;
        gm.OnTurnTimerUpdated -= Server_OnTurnTimerUpdated;
        gm.OnTurnTimerExpired -= Server_OnTurnTimerExpired;
        gm.OnMonsterSlotContentChanged -= Server_OnMonsterSlotContentChanged;
        gm.OnLootDiscardSelectionBegan -= Server_OnLootDiscardSelectionBegan;
        gm.OnPlayerDiscardingNotice -= Server_OnPlayerDiscardingNotice;
        gm.OnItemDiscardSelectionBegan -= Server_OnItemDiscardSelectionBegan;
        gm.OnLootDiscardSelectionTimedOut -= Server_OnLootDiscardSelectionTimedOut;
        gm.OnItemDiscardSelectionTimedOut -= Server_OnItemDiscardSelectionTimedOut;
        gm.OnTurnEndHealingApplied -= Server_OnTurnEndHealingApplied;
        gm.OnDeathPenaltyLootDiscarded -= Server_OnDeathPenaltyLootDiscarded;
        gm.OnDeathPenaltyItemDiscarded -= Server_OnDeathPenaltyItemDiscarded;
        gm.OnItemActivated -= Server_OnItemActivated;
        gm.OnTargetingStarted -= Server_OnTargetingStarted;
        gm.OnChainLinkAdded -= Server_OnChainLinkAdded;
        gm.OnChainWindowOpened -= Server_OnChainWindowOpened;
        gm.OnChainWindowRestarted -= Server_OnChainWindowRestarted;
        gm.OnChainWindowClosed -= Server_OnChainWindowClosed;
        gm.OnChainLinkResolving -= Server_OnChainLinkResolving;
        gm.OnChainLinkCancelled -= Server_OnChainLinkCancelled;
        gm.OnChainLinkResolved -= Server_OnChainLinkResolved;
        gm.OnChainClosed -= Server_OnChainClosed;
        gm.OnChainRollChanged -= Server_OnChainRollChanged;
        gm.OnPlayerLootStateChanged -= Server_OnPlayerLootStateChanged;
        gm.OnCreditCardChanged -= Server_OnCreditCardChanged;
        gm.OnItemStateChanged -= Server_OnItemStateChanged;
        gm.OnCoinLossAnimation -= Server_OnCoinLossAnimation;
        TargetingManager.OnTargetingUserCanceled -= Server_OnHostTargetingCanceled;
        gm.OnItemRecharged -= Server_OnItemRecharged;
        gm.OnPassiveItemTriggered -= Server_OnPassiveItemTriggered;
        gm.OnHandCardRemoved -= Server_OnHandCardRemoved;
        gm.OnHandCardGained -= Server_OnHandCardGained;
        gm.OnPileMoved -= Server_OnPileMoved;
        gm.OnShopCurseBounce -= Server_OnShopCurseBounce;
        gm.OnMonsterReturnToDeckFlight -= Server_OnMonsterReturnToDeckFlight;
        gm.OnFamineCountsChanged -= Server_OnFamineCountsChanged;
        gm.OnSocialGoalsChanged -= Server_OnSocialGoalsChanged;
        gm.OnGameLog -= Server_OnGameLog;
        gm.OnActionDenied -= Server_OnActionDenied;
        gm.OnTurnStartingForSave -= Server_OnTurnStartingForSave;
        gm.OnCoinsPaid -= Server_OnCoinsPaid;
        gm.OnMirrorBuffChanged -= Server_OnMirrorBuffChanged;
        gm.OnRoomDeniedPulse -= Server_OnRoomDeniedPulse;
        gm.OnHandToHandFlight -= Server_OnHandToHandFlight;
    }

    /// <summary>Reenvía a los clientes el estado de turno de cada jugador (ataques disponibles, jugadas de Loot, bufos) un par de frames
    /// después de empezar a reflejar la partida: lo que cambió antes (inicio del primer turno) no les llegaba.</summary>
    private System.Collections.IEnumerator Server_ResendLootStatesSoon()
    {
        yield return null;
        yield return null; // deja correr ReconcileExtraAttacks (Berserk, Champion Belt...) del primer turno
        var gm = GameManager.Instance;
        if (!IsServer || gm == null) yield break;
        foreach (var p in gm.GetAllPlayers()) if (p != null) Server_OnPlayerLootStateChanged(p);
    }

    private void Server_OnReadyForNetworkSync()
    {
        if (!IsServer) return;
        var gm = GameManager.Instance;
        var players = gm.GetAllPlayers();
        _cachedCharacters = players.Select(p => (int)p.character).ToArray();
        gm.GetShuffledDeckIds(out var lootList, out var treasureList, out var monsterList, out var roomList);
        _cachedLootIds = lootList.ToArray();
        _cachedTreasureIds = treasureList.ToArray();
        _cachedMonsterIds = monsterList.ToArray();
        _cachedRoomIds = roomList.ToArray();
        _cachedEdenItemId = _edenItemId;
        _cachedBonusSoulIds = gm.GetBonusSoulIds();
        _setupBroadcasted = true;

        InitialSetupClientRpc(_cachedCharacters, _cachedLootIds, _cachedTreasureIds, _cachedMonsterIds, _cachedRoomIds, _cachedEdenItemId, _cachedBonusSoulIds);
    }

    private void SendInitialSetupToClient(ulong clientId)
    {
        var rpcParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } };
        InitialSetupClientRpc(_cachedCharacters, _cachedLootIds, _cachedTreasureIds, _cachedMonsterIds, _cachedRoomIds, _cachedEdenItemId, _cachedBonusSoulIds ?? new int[0], rpcParams);
    }

    [ClientRpc]
    private void InitialSetupClientRpc(int[] characters, int[] lootIds, int[] treasureIds, int[] monsterIds, int[] roomIds, int edenItemId, int[] bonusSoulIds, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return; // el host ya corrió su propio setup real
        _setupBroadcastReceived = true;

        Debug.Log($"[NetworkGameBridge][DIAG] InitialSetupClientRpc recibido. characters=[{string.Join(", ", characters.Select((c, i) => $"j{i}={(CharacterType)c}"))}]");

        // El setup real ya va a empezar: ocultar el mensaje de "esperando a los demás".
        (CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include))?.HideSelectionPanel();
        _awaitingOtherPlayersCharacterChoice = false;

        var gm = GameManager.Instance;
        // El servidor ya recortó su lista de jugadores a la cantidad elegida (Host); acá
        // se replica el mismo recorte a partir del largo del array recibido, porque cada
        // cliente arranca con su propia lista local (los 4 jugadores precargados en la
        // escena) sin saber cuántos participan realmente en esta partida.
        gm.TrimPlayersTo(characters.Length);

        var charList = characters.Select(c => (CharacterType)c).ToList();
        gm.ApplyNetworkedCharacterSelections(charList);
        // Mi selección local (StartLocalCharacterSelectionClientRpc) solo conocía mi propio
        // personaje; ahora que ya sé el de todos, refrescar el tablero completo.
        FindFirstObjectByType<BoardUIManager>()?.TrySetup();

        _cardRegistry = gm.BuildCardRegistry();
        gm.ApplySyncedDecks(new List<int>(lootIds), new List<int>(treasureIds), new List<int>(monsterIds), new List<int>(roomIds ?? new int[0]), _cardRegistry);

        gm.SetEdenItem(edenItemId, _cardRegistry);
        gm.SetPendingBonusSoulIds(bonusSoulIds ?? new int[0]);

        // Corre el setup real (ítems eternos, slots de monstruos, tienda, manos, primer turno)
        // de forma determinista, ya que los mazos y personajes son idénticos a los del servidor.
        gm.ContinueGameSetup();

        // RebuildCurrentPlayerHandUI() (llamado dentro de ContinueGameSetup) vincula la mano
        // visual al jugador ACTUAL de turno (jugador 0), no necesariamente al mío. Corregirlo
        // apuntando mi mano al jugador que realmente controlo (tras la presentación de almas globales, cuando ya se repartió).
        StartCoroutine(RebindLocalHandAfterIntro());
    }

    private System.Collections.IEnumerator RebindLocalHandAfterIntro()
    {
        var gm = GameManager.Instance;
        while (gm != null && gm.SetupIntroRunning) yield return null;
        if (gm != null && LocalPlayerIndex >= 0)
        {
            var me = gm.GetPlayer(LocalPlayerIndex);
            if (me != null) gm.RebuildHandUIForPlayer(me);
        }
    }

    // ---- Almas globales ----
    private void Server_OnBonusSoulWon(int index, PlayerData p) => BonusSoulWonClientRpc(index, PlayerIndex(p));
    private void Server_OnBonusSoulCounterChanged(int index, int value) { if (IsServer) BonusSoulCounterClientRpc(index, value); }

    [ClientRpc]
    private void BonusSoulCounterClientRpc(int index, int value)
    {
        if (IsServer) return;
        GameManager.Instance?.Network_MirrorBonusSoulCounter(index, value);
    }

    [ClientRpc]
    private void BonusSoulWonClientRpc(int index, int playerIndex)
    {
        if (IsServer) return;
        GameManager.Instance?.Network_MirrorBonusSoulWon(index, GameManager.Instance.GetPlayer(playerIndex));
    }

    private CardData ResolveCard(int cardId)
    {
        if (cardId < 0) return null;
        if (_cardRegistry == null) _cardRegistry = GameManager.Instance.BuildCardRegistry();
        return _cardRegistry.TryGetValue(cardId, out var so) && so != null ? so.ToCardData() : null;
    }

    private static int PlayerIndex(PlayerData p) => p?.playerId ?? -1;

    // ============================================================
    // Cliente -> Servidor: acciones del jugador
    // ============================================================

    private bool TryGetSenderPlayer(ServerRpcParams rpcParams, out PlayerData player)
    {
        player = null;
        if (!clientIdToPlayerIndex.TryGetValue(rpcParams.Receive.SenderClientId, out var idx)) return false;
        player = GameManager.Instance != null ? GameManager.Instance.GetPlayer(idx) : null;
        return player != null;
    }

    private bool IsSendersTurn(ServerRpcParams rpcParams, out PlayerData player)
    {
        if (!TryGetSenderPlayer(rpcParams, out player)) return false;
        var current = GameManager.Instance.GetCurrentPlayer();
        return current != null && current == player;
    }

    [ServerRpc(RequireOwnership = false)]
    public void RequestEndTurnServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!IsSendersTurn(rpcParams, out _)) return;
        if (GameManager.Instance.ForcedAttackBlocks(GameManager.Instance.GetCurrentPlayer()))
        {
            LocalHintClientRpc(GameManager.Instance.ForcedAttackHint + " antes de pasar el turno", new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { rpcParams.Receive.SenderClientId } } });
            return;
        }
        if (GameManager.Instance.IsTurnEndBlockedByActivity()) return; // cadena/animación en curso
        // GameManager.EndCurrentTurn() ya bloquea por isInCombat/awaitingDeckOverlayPlacement
        // (estado propio, visible ahí). _pendingTargetPlay (selección de objetivo para una
        // carta, p.ej. una bomba) vive solo acá, así que hay que chequearlo por separado —
        // terminar el turno con eso todavía pendiente dejaría la selección huérfana y
        // bloquearía cualquier otra carta con objetivo por el resto de la partida.
        if (_pendingTargetPlay != null)
        {
            Debug.LogWarning("[NetworkGameBridge][DIAG] RequestEndTurnServerRpc bloqueado: hay una selección de objetivo pendiente (p.ej. una bomba).");
            return;
        }
        GameManager.Instance.EndCurrentTurn();
    }

    [ServerRpc(RequireOwnership = false)]
    public void RequestBuyShopServerRpc(int slotIndex, ServerRpcParams rpcParams = default)
    {
        if (!IsSendersTurn(rpcParams, out var player)) return;
        GameManager.Instance.TryBuyFromShopSlot(player, slotIndex, out _);
    }

    [ServerRpc(RequireOwnership = false)]
    public void RequestBuyDeckServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!IsSendersTurn(rpcParams, out var player)) return;
        GameManager.Instance.TryBuyFromTreasureDeck(player, out _, out _);
    }

    /// <summary>
    /// Robar la carta de Loot de la fase Draw. A diferencia de todas las demás acciones de
    /// jugador, TurnPhaseUI.OnDrawButtonClicked llamaba a GameManager.TryDrawCardWithAnimation()
    /// directo, sin chequear turno ni IsRemoteClient — un cliente remoto corría el robo entero
    /// en su propio proceso (mazo local sin sincronizar, fase cambiada solo ahí) en vez de
    /// pedírselo al servidor. Esto rompía CADA turno para cualquier jugador remoto.
    /// </summary>
    [ServerRpc(RequireOwnership = false)]
    public void RequestDrawCardServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!IsSendersTurn(rpcParams, out _)) return;
        GameManager.Instance.TryDrawCardWithAnimation();
    }

    [ServerRpc(RequireOwnership = false)]
    public void RequestPlayCardServerRpc(int handIndex, int expectedCardId = -1, ServerRpcParams rpcParams = default)
    {
        // Cualquier jugador con permiso de jugar Loot ahora (su turno, o respondiendo en una ventana
        // de la cadena con la habilidad del personaje lista) — no solo el jugador del turno.
        if (!TryGetSenderPlayer(rpcParams, out var player))
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestPlayCardServerRpc rechazado: remitente sin jugador (handIndex={handIndex}).");
            return;
        }
        // La mano del cliente no coincide con la real (carta fantasma o desfasada): antes se jugaba OTRA carta, la que estaba en ese
        // índice en el servidor. Ahora se busca la carta pedida; si no la tiene, se le corrige la mano y no se juega nada.
        if (expectedCardId >= 0 && (handIndex < 0 || handIndex >= player.hand.Count || player.hand[handIndex] == null || player.hand[handIndex].cardId != expectedCardId))
        {
            int real = player.hand.FindIndex(c => c != null && c.cardId == expectedCardId);
            Debug.LogWarning($"[NetworkGameBridge] {player.playerName} pidió jugar la carta {expectedCardId} en el índice {handIndex}, pero ahí no está (índice real={real}): se corrige su mano.");
            Server_ResyncPlayerCards(player);
            if (real < 0) return;
            handIndex = real;
        }
        if (handIndex >= 0 && handIndex < player.hand.Count && player.hand[handIndex].cardType == CardType.Loot && !GameManager.Instance.CanPlayLootCard(player, player.hand[handIndex]))
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestPlayCardServerRpc rechazado: {player.playerName} no puede jugar Loot ahora. handIndex={handIndex}, carta en ese índice (servidor)='{player.hand[handIndex].cardName}', mano(servidor)=[{string.Join(", ", player.hand.ConvertAll(c => c != null ? c.cardName : "null"))}], {GameManager.Instance.ExplainLootPermission(player)}");
            return;
        }
        if (handIndex >= 0 && handIndex < player.hand.Count && player.hand[handIndex].cardType != CardType.Loot && !IsSendersTurn(rpcParams, out _))
        {
            Debug.LogWarning("[NetworkGameBridge][DIAG] RequestPlayCardServerRpc rechazado: no es el turno del que pidió jugar.");
            return;
        }
        if (handIndex < 0 || handIndex >= player.hand.Count)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestPlayCardServerRpc: handIndex {handIndex} fuera de rango (mano tiene {player.hand.Count}).");
            return;
        }

        var card = player.hand[handIndex];
        int playerIdx = PlayerIndex(player);
        int cardId = card.cardId;

        // Si la carta requiere elegir un objetivo (p.ej. una bomba), NO se puede resolver acá
        // de una: GameManager.RequestPlayCard() abriría el TargetingManager LOCAL, que vive en
        // la pantalla del servidor/host, dejando al host elegir el objetivo por cualquier
        // cliente remoto que juegue esa carta. En vez de eso, se le pide al cliente DUEÑO de la
        // carta que elija el objetivo en su propia pantalla (único lugar donde debe verse el
        // overlay de selección) y se espera su respuesta antes de resolver la jugada.
        if (GameManager.Instance.CardEffectsRequireTarget(card, out var allowedTargets))
        {
            if (allowedTargets.Contains(TargetType.ChainLink) && !GameManager.Instance.HasChainLinkTargets())
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestPlayCardServerRpc: '{card.cardName}' apunta a un eslabón y no hay ninguno que cancelar.");
                return;
            }
            if (_pendingTargetPlay != null)
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestPlayCardServerRpc: ya hay una selección de objetivo pendiente (jugador {_pendingTargetPlay.playerIndex}), se ignora esta nueva solicitud.");
                return;
            }
            _pendingTargetPlay = new PendingTargetPlay
            {
                playerIndex = playerIdx,
                handIndex = handIndex,
                cardId = cardId,
                senderClientId = rpcParams.Receive.SenderClientId
            };
            var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { rpcParams.Receive.SenderClientId } } };
            BeginRemoteTargetingClientRpc(cardId, allowedTargets.Select(t => (int)t).ToArray(), targetParams);
            BeginTargetingAnnounce(playerIdx, card);
            Debug.Log($"[NetworkGameBridge][DIAG] RequestPlayCardServerRpc: '{card.cardName}' (jugador {playerIdx}) requiere objetivo, esperando selección remota.");
            return;
        }

        int handCountBefore = player.hand.Count;
        GameManager.Instance.RequestPlayCard(player, card);
        Debug.Log($"[NetworkGameBridge][DIAG] Jugador {playerIdx} jugó '{card.cardName}' (handIndex={handIndex}, cardId={cardId}). Mano antes={handCountBefore}, ahora={player.hand.Count} (servidor).");
        FinishRemotePlayedCard(playerIdx, handIndex, card);
    }

    /// <summary>
    /// Pasos comunes tras resolver (sin objetivo o con objetivo ya elegido) una carta jugada
    /// por un cliente remoto: liberar la supresión de descarte que quedaría trabada porque la
    /// mano local del host nunca "encuentra" esta carta, y avisar a todos los clientes en qué
    /// índice de mano se jugó (para que puedan sincronizar su copia de esa mano).
    /// </summary>
    private void FinishRemotePlayedCard(int playerIdx, int handIndex, CardData card)
    {
        if (card.cardType == CardType.Loot)
        {
            GameManager.Instance.ForceClearDiscardSuppression(CardType.Loot);
        }

        // Una vez jugada, la carta ya es información pública (deja de estar en la mano oculta).
        // El aviso grande y el mirror de conteo para los demás jugadores se manejan de forma
        // unificada desde Server_OnCardPlayedGeneric (suscrito a GameManager.OnCardPlayed),
        // que cubre tanto esta jugada como las que el host hace directamente sin ServerRpc.
        CardPlayedAtIndexClientRpc(playerIdx, handIndex, card.cardId);
    }

    /// <summary>
    /// Servidor: un efecto obliga a 'player' (cliente remoto) a jugar 'card' con objetivo (Distant Admiration).
    /// Se le pide el objetivo en su pantalla igual que si la hubiera jugado él (misma respuesta SubmitTargetSelectionServerRpc).
    /// </summary>
    public bool Server_BeginForcedTargetPlay(PlayerData player, CardData card)
    {
        if (!IsServer || player == null || card == null || GameManager.Instance == null) return false;
        int idx = PlayerIndex(player);
        if (idx < 0 || idx == LocalPlayerIndex || _pendingTargetPlay != null) return false;
        if (!GameManager.Instance.CardEffectsRequireTarget(card, out var allowedTargets)) return false;
        var clientId = GetClientIdForPlayerIndex(idx);
        if (!clientId.HasValue) return false;
        _pendingTargetPlay = new PendingTargetPlay { playerIndex = idx, handIndex = player.hand.IndexOf(card), cardId = card.cardId, senderClientId = clientId.Value };
        var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId.Value } } };
        BeginRemoteTargetingClientRpc(card.cardId, allowedTargets.Select(t => (int)t).ToArray(), targetParams);
        BeginTargetingAnnounce(idx, card);
        return true;
    }

    private class PendingTargetPlay
    {
        public int playerIndex;
        public int handIndex;
        public int cardId;
        public ulong senderClientId;
        public float elapsedSeconds;
    }
    private PendingTargetPlay _pendingTargetPlay;

    /// <summary>Hay una selección de objetivo remota pendiente (carta, objeto o habilidad): la ventana de la cadena espera.</summary>
    public bool HasPendingSelection => _pendingTargetPlay != null || _pendingItemActivation != null || _pendingAbilityActivation != null;
    private const float PendingTargetPlayTimeoutSeconds = GameClock.NoLimit;

    /// <summary>
    /// Servidor -> SOLO el cliente dueño de la carta: pide que elija un objetivo localmente.
    /// A propósito es un ClientRpc dirigido (targetParams con un único TargetClientIds) y no un
    /// broadcast: el overlay de selección (TargetingManager.BeginTargeting) solo debe
    /// aparecer en la pantalla de quien está jugando la carta, nadie más.
    /// </summary>
    [ClientRpc]
    private void BeginRemoteTargetingClientRpc(int cardId, int[] allowedTargetTypes, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return; // el host nunca llega a esto: su propio RequestPlayCard abre el targeting localmente
        var card = ResolveCard(cardId);
        if (card == null || TargetingManager.Instance == null)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] BeginRemoteTargetingClientRpc: no se pudo iniciar (card={(card == null ? "NULL" : card.cardName)}, TargetingManager={(TargetingManager.Instance == null ? "NULL" : "ok")}).");
            return;
        }
        var allowed = new HashSet<TargetType>();
        foreach (var t in allowedTargetTypes) allowed.Add((TargetType)t);

        Debug.Log($"[NetworkGameBridge][DIAG] BeginRemoteTargetingClientRpc: iniciando selección local de objetivo para '{card.cardName}'.");
        var unhookCancel = HookRemoteTargetingCancel();
        GameManager.Instance.SetLinkSelectionSource(card);
        GameManager.Instance.SetSelfTargetExclusion(LocalPlayerIndex, card); // Joker: no a sí mismo
        GameManager.Instance.BeginTargetSelection(allowed, (selection) =>
        {
            unhookCancel();
            int targetPlayerIdx = selection.targetPlayer != null ? selection.targetPlayer.playerId : -1;
            int targetMonsterSlotIdx = -1;
            if (selection.targetType == TargetType.Monster && selection.targetMonsterCard != null && MonsterSlotManager.Instance != null)
            {
                var slots = MonsterSlotManager.Instance.GetAllSlots();
                targetMonsterSlotIdx = slots.FindIndex(s => s.CurrentMonster == selection.targetMonsterCard);
            }
            SubmitTargetSelectionServerRpc(cardId, (int)selection.targetType, targetPlayerIdx, targetMonsterSlotIdx, selection.targetType == TargetType.Deck ? (int)selection.targetDeck : selection.targetLinkId);
        });
    }

    [ServerRpc(RequireOwnership = false)]
    private void SubmitTargetSelectionServerRpc(int cardId, int targetTypeInt, int targetPlayerIndex, int targetMonsterSlotIndex, int targetLinkId, ServerRpcParams rpcParams = default)
    {
        if (_pendingTargetPlay == null || _pendingTargetPlay.senderClientId != rpcParams.Receive.SenderClientId || _pendingTargetPlay.cardId != cardId)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] SubmitTargetSelectionServerRpc: no coincide con ninguna selección pendiente (cardId={cardId}, sender={rpcParams.Receive.SenderClientId}).");
            return;
        }
        var pending = _pendingTargetPlay;
        _pendingTargetPlay = null;

        var player = GameManager.Instance.GetPlayer(pending.playerIndex);
        var card = player?.hand.Find(c => c.cardId == cardId);
        if (player == null || card == null)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] SubmitTargetSelectionServerRpc: jugador o carta ya no válidos (playerIndex={pending.playerIndex}, cardId={cardId}).");
            return;
        }

        // Reconstruir el mismo TargetSelection que WorldTargetable.BuildSelection() arma
        // localmente para el host, pero usando las referencias reales del servidor.
        var selection = new TargetSelection { targetType = (TargetType)targetTypeInt };
        switch (selection.targetType)
        {
            case TargetType.Deck:
                selection.targetDeck = (DeckType)targetLinkId; // el mazo viaja en el mismo campo entero que el id de eslabón
                break;
            case TargetType.ChainLink:
                selection.targetLinkId = targetLinkId;
                break;
            case TargetType.Player:
                selection.targetPlayer = targetPlayerIndex >= 0 ? GameManager.Instance.GetPlayer(targetPlayerIndex) : null;
                break;
            case TargetType.Monster:
                var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                if (slots != null && targetMonsterSlotIndex >= 0 && targetMonsterSlotIndex < slots.Count)
                {
                    selection.targetMonsterCard = slots[targetMonsterSlotIndex].CurrentMonster;
                }
                break;
        }

        Debug.Log($"[NetworkGameBridge][DIAG] SubmitTargetSelectionServerRpc: resolviendo '{card.cardName}' (jugador {pending.playerIndex}) con objetivo {selection.targetType}.");
        GameManager.Instance.ResolvePlayCardWithTarget(player, card, selection);
        FinishRemotePlayedCard(pending.playerIndex, pending.handIndex, card);
    }

    // ============================================================
    // Activación de objetos Activos (CardPreviewUI botón "Usar" sobre un ítem del tablero).
    // A diferencia de jugar una carta de mano, un objeto activo se puede usar en el turno de
    // CUALQUIER jugador (GameManager.CanActivateItem no restringe por turno) — por eso acá se
    // valida DUEÑO (TryGetSenderPlayer + que el ítem esté en su activeItems), no turno.
    // ============================================================

    private class PendingItemActivation
    {
        public int playerIndex;
        public int cardId;
        public ulong senderClientId;
        public float elapsedSeconds;
    }
    private PendingItemActivation _pendingItemActivation;
    private const float PendingItemActivationTimeoutSeconds = GameClock.NoLimit;

    private CardData FindOwnedActiveItem(PlayerData player, int cardId)
    {
        // También los pasivos: tienen habilidades de pago (The Poop) y contadores que se replican
        return player?.activeItems.Find(c => c != null && c.cardId == cardId) ?? player?.passiveItems.Find(c => c != null && c.cardId == cardId);
    }

    [ServerRpc(RequireOwnership = false)]
    public void RequestActivateItemServerRpc(int cardId, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player))
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestActivateItemServerRpc: clientId {rpcParams.Receive.SenderClientId} no está mapeado a ningún jugador.");
            return;
        }
        var item = FindOwnedActiveItem(player, cardId);
        if (item == null || !GameManager.Instance.CanActivateItem(player, item))
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestActivateItemServerRpc: jugador {PlayerIndex(player)} no puede activar cardId={cardId} ahora.");
            return;
        }

        int playerIdx = PlayerIndex(player);

        if (GameManager.Instance.DoesItemRequireTarget(item, out var allowedTargets))
        {
            if (_pendingItemActivation != null)
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestActivateItemServerRpc: ya hay una activación de objeto pendiente (jugador {_pendingItemActivation.playerIndex}), se ignora esta nueva solicitud.");
                return;
            }
            _pendingItemActivation = new PendingItemActivation
            {
                playerIndex = playerIdx,
                cardId = cardId,
                senderClientId = rpcParams.Receive.SenderClientId
            };
            var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { rpcParams.Receive.SenderClientId } } };
            BeginRemoteItemTargetingClientRpc(cardId, allowedTargets.Select(t => (int)t).ToArray(), targetParams);
            BeginTargetingAnnounce(playerIdx, item);
            Debug.Log($"[NetworkGameBridge][DIAG] RequestActivateItemServerRpc: '{item.cardName}' (jugador {playerIdx}) requiere objetivo, esperando selección remota.");
            return;
        }

        GameManager.Instance.UseActiveItem(player, item);
    }

    /// <summary>Igual que BeginRemoteTargetingClientRpc, pero el origen es un objeto activo, no una carta de mano.</summary>
    [ClientRpc]
    private void BeginRemoteItemTargetingClientRpc(int cardId, int[] allowedTargetTypes, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var card = ResolveCard(cardId);
        if (card == null || TargetingManager.Instance == null)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] BeginRemoteItemTargetingClientRpc: no se pudo iniciar (card={(card == null ? "NULL" : card.cardName)}, TargetingManager={(TargetingManager.Instance == null ? "NULL" : "ok")}).");
            return;
        }
        var allowed = new HashSet<TargetType>();
        foreach (var t in allowedTargetTypes) allowed.Add((TargetType)t);

        Debug.Log($"[NetworkGameBridge][DIAG] BeginRemoteItemTargetingClientRpc: iniciando selección local de objetivo para '{card.cardName}'.");
        var unhookCancel = HookRemoteTargetingCancel();
        GameManager.Instance.SetLinkSelectionSource(card);
        GameManager.Instance.SetSelfTargetExclusion(LocalPlayerIndex, card); // Joker: no a sí mismo
        GameManager.Instance.BeginTargetSelection(allowed, (selection) =>
        {
            unhookCancel();
            int targetPlayerIdx = selection.targetPlayer != null ? selection.targetPlayer.playerId : -1;
            int targetMonsterSlotIdx = -1;
            if (selection.targetType == TargetType.Monster && selection.targetMonsterCard != null && MonsterSlotManager.Instance != null)
            {
                var slots = MonsterSlotManager.Instance.GetAllSlots();
                targetMonsterSlotIdx = slots.FindIndex(s => s.CurrentMonster == selection.targetMonsterCard);
            }
            SubmitItemTargetSelectionServerRpc(cardId, (int)selection.targetType, targetPlayerIdx, targetMonsterSlotIdx, selection.targetType == TargetType.Deck ? (int)selection.targetDeck : selection.targetLinkId);
        });
    }

    [ServerRpc(RequireOwnership = false)]
    private void SubmitItemTargetSelectionServerRpc(int cardId, int targetTypeInt, int targetPlayerIndex, int targetMonsterSlotIndex, int targetLinkId, ServerRpcParams rpcParams = default)
    {
        if (_pendingItemActivation == null || _pendingItemActivation.senderClientId != rpcParams.Receive.SenderClientId || _pendingItemActivation.cardId != cardId)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] SubmitItemTargetSelectionServerRpc: no coincide con ninguna activación pendiente (cardId={cardId}, sender={rpcParams.Receive.SenderClientId}).");
            return;
        }
        var pending = _pendingItemActivation;
        _pendingItemActivation = null;

        var player = GameManager.Instance.GetPlayer(pending.playerIndex);
        var item = FindOwnedActiveItem(player, cardId);
        if (player == null || item == null)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] SubmitItemTargetSelectionServerRpc: jugador u objeto ya no válidos (playerIndex={pending.playerIndex}, cardId={cardId}).");
            return;
        }

        var selection = new TargetSelection { targetType = (TargetType)targetTypeInt };
        switch (selection.targetType)
        {
            case TargetType.Deck:
                selection.targetDeck = (DeckType)targetLinkId; // el mazo viaja en el mismo campo entero que el id de eslabón
                break;
            case TargetType.ChainLink:
                selection.targetLinkId = targetLinkId;
                break;
            case TargetType.Player:
                selection.targetPlayer = targetPlayerIndex >= 0 ? GameManager.Instance.GetPlayer(targetPlayerIndex) : null;
                break;
            case TargetType.Monster:
                var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                if (slots != null && targetMonsterSlotIndex >= 0 && targetMonsterSlotIndex < slots.Count)
                {
                    selection.targetMonsterCard = slots[targetMonsterSlotIndex].CurrentMonster;
                }
                break;
        }

        Debug.Log($"[NetworkGameBridge][DIAG] SubmitItemTargetSelectionServerRpc: resolviendo '{item.cardName}' (jugador {pending.playerIndex}) con objetivo {selection.targetType}.");
        GameManager.Instance.ResolveActiveItemWithTarget(player, item, selection);
    }

    // ============================================================
    // Activación de una habilidad específica de un objeto multi-habilidad (ej: The Bone, panel
    // de habilidades de CardPreviewUI). Calcado del bloque de activación de un objeto de una
    // sola habilidad de arriba, pero llevando también abilityIndex.
    // ============================================================

    private class PendingAbilityActivation
    {
        public int playerIndex;
        public int cardId;
        public int abilityIndex;
        public ulong senderClientId;
        public float elapsedSeconds;
    }
    private PendingAbilityActivation _pendingAbilityActivation;

    [ServerRpc(RequireOwnership = false)]
    public void RequestUseAbilityServerRpc(int cardId, int abilityIndex, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player))
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestUseAbilityServerRpc: clientId {rpcParams.Receive.SenderClientId} no está mapeado a ningún jugador.");
            return;
        }
        Debug.Log($"[NetworkGameBridge][DIAG] RequestUseAbilityServerRpc recibido: jugador {PlayerIndex(player)}, cardId={cardId}, habilidad={abilityIndex}");
        var item = FindOwnedActiveItem(player, cardId);
        if (item == null || !GameManager.Instance.CanActivateAbility(player, item, abilityIndex))
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestUseAbilityServerRpc: jugador {PlayerIndex(player)} no puede activar cardId={cardId} habilidad={abilityIndex} ahora. {(item == null ? "objeto NO encontrado en activeItems del servidor" : GameManager.Instance.ExplainAbility(player, item, abilityIndex))}");
            return;
        }

        int playerIdx = PlayerIndex(player);

        if (GameManager.Instance.DoesAbilityRequireTarget(item, abilityIndex, out var allowedTargets))
        {
            if (_pendingAbilityActivation != null)
            {
                Debug.LogWarning($"[NetworkGameBridge][DIAG] RequestUseAbilityServerRpc: ya hay una activación de habilidad pendiente (jugador {_pendingAbilityActivation.playerIndex}), se ignora esta nueva solicitud.");
                return;
            }
            _pendingAbilityActivation = new PendingAbilityActivation
            {
                playerIndex = playerIdx,
                cardId = cardId,
                abilityIndex = abilityIndex,
                senderClientId = rpcParams.Receive.SenderClientId
            };
            var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { rpcParams.Receive.SenderClientId } } };
            BeginRemoteAbilityTargetingClientRpc(cardId, abilityIndex, allowedTargets.Select(t => (int)t).ToArray(), targetParams);
            BeginTargetingAnnounce(playerIdx, item);
            Debug.Log($"[NetworkGameBridge][DIAG] RequestUseAbilityServerRpc: '{item.cardName}' habilidad {abilityIndex} (jugador {playerIdx}) requiere objetivo, esperando selección remota.");
            return;
        }

        GameManager.Instance.RequestUseAbility(player, item, abilityIndex);
    }

    /// <summary>Igual que BeginRemoteItemTargetingClientRpc, pero para una habilidad específica de un objeto multi-habilidad.</summary>
    [ClientRpc]
    private void BeginRemoteAbilityTargetingClientRpc(int cardId, int abilityIndex, int[] allowedTargetTypes, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var card = ResolveCard(cardId);
        if (card == null || TargetingManager.Instance == null)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] BeginRemoteAbilityTargetingClientRpc: no se pudo iniciar (card={(card == null ? "NULL" : card.cardName)}, TargetingManager={(TargetingManager.Instance == null ? "NULL" : "ok")}).");
            return;
        }
        var allowed = new HashSet<TargetType>();
        foreach (var t in allowedTargetTypes) allowed.Add((TargetType)t);

        Debug.Log($"[NetworkGameBridge][DIAG] BeginRemoteAbilityTargetingClientRpc: iniciando selección local de objetivo para '{card.cardName}' habilidad {abilityIndex}.");
        var unhookCancel = HookRemoteTargetingCancel();
        GameManager.Instance.SetLinkSelectionSource(card, abilityIndex);
        GameManager.Instance.BeginTargetSelection(allowed, (selection) =>
        {
            unhookCancel();
            int targetPlayerIdx = selection.targetPlayer != null ? selection.targetPlayer.playerId : -1;
            int targetMonsterSlotIdx = -1;
            if (selection.targetType == TargetType.Monster && selection.targetMonsterCard != null && MonsterSlotManager.Instance != null)
            {
                var slots = MonsterSlotManager.Instance.GetAllSlots();
                targetMonsterSlotIdx = slots.FindIndex(s => s.CurrentMonster == selection.targetMonsterCard);
            }
            SubmitAbilityTargetSelectionServerRpc(cardId, abilityIndex, (int)selection.targetType, targetPlayerIdx, targetMonsterSlotIdx, selection.targetType == TargetType.Deck ? (int)selection.targetDeck : selection.targetLinkId);
        });
    }

    [ServerRpc(RequireOwnership = false)]
    private void SubmitAbilityTargetSelectionServerRpc(int cardId, int abilityIndex, int targetTypeInt, int targetPlayerIndex, int targetMonsterSlotIndex, int targetLinkId, ServerRpcParams rpcParams = default)
    {
        if (_pendingAbilityActivation == null || _pendingAbilityActivation.senderClientId != rpcParams.Receive.SenderClientId
            || _pendingAbilityActivation.cardId != cardId || _pendingAbilityActivation.abilityIndex != abilityIndex)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] SubmitAbilityTargetSelectionServerRpc: no coincide con ninguna activación pendiente (cardId={cardId}, abilityIndex={abilityIndex}, sender={rpcParams.Receive.SenderClientId}).");
            return;
        }
        var pending = _pendingAbilityActivation;
        _pendingAbilityActivation = null;

        var player = GameManager.Instance.GetPlayer(pending.playerIndex);
        var item = FindOwnedActiveItem(player, cardId);
        if (player == null || item == null)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] SubmitAbilityTargetSelectionServerRpc: jugador u objeto ya no válidos (playerIndex={pending.playerIndex}, cardId={cardId}).");
            return;
        }

        var selection = new TargetSelection { targetType = (TargetType)targetTypeInt };
        switch (selection.targetType)
        {
            case TargetType.Deck:
                selection.targetDeck = (DeckType)targetLinkId; // el mazo viaja en el mismo campo entero que el id de eslabón
                break;
            case TargetType.ChainLink:
                selection.targetLinkId = targetLinkId;
                break;
            case TargetType.Player:
                selection.targetPlayer = targetPlayerIndex >= 0 ? GameManager.Instance.GetPlayer(targetPlayerIndex) : null;
                break;
            case TargetType.Monster:
                var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                if (slots != null && targetMonsterSlotIndex >= 0 && targetMonsterSlotIndex < slots.Count)
                {
                    selection.targetMonsterCard = slots[targetMonsterSlotIndex].CurrentMonster;
                }
                break;
        }

        Debug.Log($"[NetworkGameBridge][DIAG] SubmitAbilityTargetSelectionServerRpc: resolviendo '{item.cardName}' habilidad {abilityIndex} (jugador {pending.playerIndex}) con objetivo {selection.targetType}.");
        GameManager.Instance.ResolveAbilityWithTarget(player, item, abilityIndex, selection);
    }

    /// <summary>Battle Royale: el jugador activo ataca a otro jugador (índice = playerId).</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RequestAttackPlayerServerRpc(int targetPlayerIndex, ServerRpcParams rpcParams = default)
    {
        if (!IsSendersTurn(rpcParams, out var player)) return;
        var target = GameManager.Instance.GetPlayer(targetPlayerIndex);
        if (target == null) return;
        GameManager.Instance.AttackPlayer(player, target);
    }

    private void Server_OnPvpMarkerChanged(PlayerData target, bool show)
    {
        if (!IsServer || target == null) return;
        PvpMarkerClientRpc(PlayerIndex(target), show);
    }

    [ClientRpc]
    private void PvpMarkerClientRpc(int targetIndex, bool show)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorPvpMarker(gm.GetPlayer(targetIndex), show);
    }

    private void Server_OnItemTransferred(PlayerData from, PlayerData to, CardData card)
    {
        if (!IsServer || from == null || to == null || card == null) return;
        ItemTransferredClientRpc(PlayerIndex(from), PlayerIndex(to), card.cardId, card.counters, card.isReady);
    }

    [ClientRpc]
    private void ItemTransferredClientRpc(int fromIndex, int toIndex, int cardId, int counters, bool isReady)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        var card = ResolveCard(cardId);
        if (card == null) return;
        card.counters = counters;
        card.isReady = isReady;
        gm.Network_MirrorItemTransferred(gm.GetPlayer(fromIndex), gm.GetPlayer(toIndex), card);
    }

    [ServerRpc(RequireOwnership = false)]
    public void RequestAttackServerRpc(int monsterSlotIndex, ServerRpcParams rpcParams = default)
    {
        if (!IsSendersTurn(rpcParams, out var player)) return;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null || monsterSlotIndex < 0 || monsterSlotIndex >= slots.Count) return;

        var slot = slots[monsterSlotIndex];
        if (GameManager.Instance.BeginCombat(player, slot))
        {
            _lastKnownMonsterHealth = int.MinValue;
            GameManager.Instance.RequestCombatRollNext(slot);
        }
    }

    [ServerRpc(RequireOwnership = false)]
    public void RequestCombatRollServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!IsSendersTurn(rpcParams, out var player)) return;
        if (_serverCombatSlot == null || _serverCombatPlayer != player) return;
        GameManager.Instance.RequestCombatRollNext(_serverCombatSlot);
    }

    // ============================================================
    // "Atacar el tope del mazo de Monstruos": igual que jugar una carta con objetivo (bombas),
    // GameManager.BeginAttackDeckTop/ConfirmDeckOverlayPlacement asumían un único proceso local
    // (mostraban su UI de "elige un slot" y esperaban el click ahí mismo). Sin este puente, la
    // acción corría entera en la pantalla de quien clickeaba el mazo, sin pasar por el servidor
    // — cada cliente terminaba robando y colocando una carta distinta de su propia copia del
    // mazo de monstruos, desincronizando el tablero entre pantallas.
    // ============================================================

    private class PendingDeckOverlay
    {
        public ulong senderClientId;
        public float elapsedSeconds;
    }
    private PendingDeckOverlay _pendingDeckOverlay;
    private const float PendingDeckOverlayTimeoutSeconds = GameClock.NoLimit;

    [ServerRpc(RequireOwnership = false)]
    public void RequestAttackDeckTopServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!IsSendersTurn(rpcParams, out var player)) return;
        if (_pendingDeckOverlay != null) return;
        if (GameManager.Instance.IsAwaitingDeckOverlayPlacement()) return;

        bool started = GameManager.Instance.BeginAttackDeckTop(player, showLocalUI: false);
        if (!started) return;

        var pendingCard = GameManager.Instance.GetPendingDeckOverlayMonster();
        if (pendingCard == null) return;

        _pendingDeckOverlay = new PendingDeckOverlay { senderClientId = rpcParams.Receive.SenderClientId };
        var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { rpcParams.Receive.SenderClientId } } };
        BeginRemoteDeckOverlayPlacementClientRpc(PlayerIndex(player), pendingCard.cardId, targetParams);
    }

    [ClientRpc]
    private void BeginRemoteDeckOverlayPlacementClientRpc(int playerIndex, int cardId, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        var card = ResolveCard(cardId);
        if (player == null || card == null) return;
        GameManager.Instance.ApplyRemoteDeckOverlayPending(card, player);
    }

    [ServerRpc(RequireOwnership = false)]
    public void SubmitDeckOverlaySlotServerRpc(int slotIndex, ServerRpcParams rpcParams = default)
    {
        if (_pendingDeckOverlay == null || _pendingDeckOverlay.senderClientId != rpcParams.Receive.SenderClientId)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] SubmitDeckOverlaySlotServerRpc: no coincide con ninguna colocación pendiente (sender={rpcParams.Receive.SenderClientId}).");
            return;
        }
        _pendingDeckOverlay = null;

        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null || slotIndex < 0 || slotIndex >= slots.Count) return;

        GameManager.Instance.ConfirmDeckOverlayPlacement(slots[slotIndex]);
    }

    // ============================================================
    // Servidor -> Clientes: mirror de eventos (juego en curso)
    // ============================================================

    private void Server_OnPhaseChanged(GamePhase phase) => PhaseChangedClientRpc((int)phase);
    private void Server_OnPlayerTurnChanged(int playerIndex)
    {
        // Un cambio de turno invalida cualquier selección de objetivo pendiente (el TargetingManager
        // de cada proceso ya se cancela solo): liberar el estado del servidor y cerrar el aviso.
        _pendingTargetPlay = null;
        _pendingItemActivation = null;
        _pendingAbilityActivation = null;
        EndTargetingAnnounce();
        TurnChangedClientRpc(playerIndex);
    }

    private void Server_OnCardDrawn(PlayerData player, CardData card)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || card == null) return;

        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (ownerClientId.HasValue)
        {
            var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } };
            CardDrawnFullClientRpc(idx, card.cardId, targetParams);
        }

        // A todos (incluido el dueño, que lo ignora porque ya recibió la carta real arriba):
        // solo el nuevo conteo de cartas, para no revelar el contenido a los demás.
        HandCountChangedClientRpc(idx, player.hand.Count);
    }

    /// <summary>
    /// Se dispara para CUALQUIER carta jugada, sin importar si la jugada la inició un
    /// cliente remoto (vía RequestPlayCardServerRpc) o el propio host (llamando a
    /// GameManager.RequestPlayCard directamente, sin pasar por ningún ServerRpc). Antes
    /// esto solo se manejaba desde RequestPlayCardServerRpc, así que cuando el HOST jugaba
    /// una carta de Loot directamente, nadie más se enteraba de que su mano bajó de tamaño
    /// (el guest seguía viendo el conteo viejo) ni se mostraba el aviso grande.
    /// </summary>
    private void Server_OnCardPlayedGeneric(PlayerData player, CardData card)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || card == null) return;

        // El aviso grande + vuelo-al-descarte (CardUsedAnnounce) solo tiene sentido para Loot
        // (carta de un solo uso que se descarta al jugarse). Los tesoros comprados se manejan
        // por separado en Server_OnTreasurePurchased/TreasurePurchasedClientRpc, que sí tienen
        // el índice del slot de la tienda (o -1 si se compró del mazo) necesario para que el
        // vuelo salga del lugar correcto en vez de un origen genérico.
        if (card.cardType != CardType.Loot) return;

        HandCountChangedClientRpc(idx, player.hand.Count);

        CardUsedAnnounceClientRpc(idx, card.cardId);
        // El propio servidor/host también es "cliente 0" de este broadcast; si fue el host
        // quien jugó, ShowCardUsedAnnounce ni se llama para él (ver guard adentro). Si fue
        // otro jugador, esto hace que el host también vea el aviso en su propia pantalla.
        if (idx != LocalPlayerIndex)
        {
            ShowCardUsedAnnounce(idx, card, flyToDiscard: card.isSingleUse);
        }
    }

    private void Server_OnCardDiscarded(PlayerData player, CardData card)
    {
        // Cubre tanto descartes de un jugador (jugó/perdió una carta) como descartes sin
        // dueño (p.ej. un monstruo sin almas que va al descarte tras morir: player=null).
        if (card == null) return;
        Debug.Log($"[NetworkGameBridge][DIAG] Server_OnCardDiscarded: jugador={(player == null ? "null" : player.playerName)}, carta='{card.cardName}' (cardId={card.cardId}, tipo={card.cardType})");
        CardDiscardedClientRpc(PlayerIndex(player), card.cardId);
    }

    /// <summary>
    /// Server_OnCardDiscarded de arriba ya sincroniza la PILA de descarte para todos, pero
    /// nunca sacaba la carta de la MANO mirrored de nadie — a diferencia de jugar una carta
    /// (que también dispara OnCardPlayed y pasa por CardPlayedAtIndexClientRpc), un descarte
    /// forzado por penalización de muerte NUNCA dispara OnCardPlayed. Sin este mirror
    /// dedicado, el conteo de mano de este jugador (y por lo tanto su abanico de mini-cartas
    /// en el tablero, y su propia mano real si es remoto) nunca se achicaba.
    /// </summary>
    private void Server_OnDeathPenaltyLootDiscarded(PlayerData player, CardData card, int handIndex)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || card == null) return;

        // Para los demás (su mano es solo un conteo con placeholders): mismo mecanismo que ya
        // usa un play normal, así que PlayerBoardDisplay.RefreshHandFan reacciona igual.
        HandCountChangedClientRpc(idx, player.hand.Count);

        // Vuelo hacia el descarte para los observadores (ver Network_MirrorLootPenaltyFlight).
        DeathPenaltyLootFlightClientRpc(idx, card.cardId);

        // Para el propio dueño, si es remoto: su mano real necesita la carta sacada de verdad,
        // no solo el conteo (que HandCountChangedClientRpc ignora para el jugador local a propósito).
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (ownerClientId.HasValue)
        {
            var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } };
            DeathPenaltyLootDiscardedClientRpc(idx, card.cardId, handIndex, targetParams);
        }
    }

    [ClientRpc]
    private void DeathPenaltyLootFlightClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;                       // el servidor ya lo anima en ApplyDeathPenaltiesRoutine
        if (playerIndex == LocalPlayerIndex) return; // el dueño lo anima su propia mano (PlayerHandUI)
        var player = GameManager.Instance.GetPlayer(playerIndex);
        var card = ResolveCard(cardId);
        if (player == null || card == null) return;
        GameManager.Instance.Network_MirrorLootPenaltyFlight(player, card);
    }

    [ClientRpc]
    private void DeathPenaltyLootDiscardedClientRpc(int playerIndex, int cardId, int handIndex, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        if (player == null) return;
        // cardId identifica el DISEÑO de la carta, no una copia física única — con 2 cartas
        // iguales en la mano (p.ej. dos "A Nickel"), RemoveAll las sacaba a las DOS por una sola
        // penalización. Solo se descartó una carta física; sacar solo la primera coincidencia.
        // Pero la posición SÍ importa: el servidor descartó la carta en 'handIndex'. Si acá se sacaba
        // otra copia del mismo cardId en una posición distinta, el ORDEN de la mano del cliente
        // divergía del servidor, y desde entonces cada carta jugada por índice era OTRA (una
        // bomba daba monedas, una moneda pedía objetivo). Primero la posición exacta; si no coincide
        // (no debería pasar), la primera con ese cardId.
        int idx = (handIndex >= 0 && handIndex < player.hand.Count && player.hand[handIndex] != null && player.hand[handIndex].cardId == cardId)
            ? handIndex
            : player.hand.FindIndex(c => c != null && c.cardId == cardId);
        CardData removed = idx >= 0 ? player.hand[idx] : null;
        if (idx >= 0) player.hand.RemoveAt(idx);
        // La carta sale del abanico volando al descarte (antes la mano se reconstruía de golpe, sin animación)
        if (playerIndex == LocalPlayerIndex) GameManager.Instance.Network_RemoveOwnHandCardWithFlight(player, removed);
        else RefreshMyHandVisual(playerIndex);
        // Este camino no dispara OnCardPlayed/OnCardDiscarded en el cliente: avisar al abanico de mini-cartas del tablero (la propia mano también)
        GameManager.Instance.Network_MirrorHandCountChanged(playerIndex, player.hand.Count);
    }

    /// <summary>
    /// Igual que Server_OnDeathPenaltyLootDiscarded, pero para el objeto no eterno destruido:
    /// GameManager.Network_MirrorItemDestroyed saca la carta de activeItems/passiveItems en
    /// CADA proceso que reciba esto (a diferencia del loot, acá TODOS los clientes necesitan
    /// el mismo tratamiento — no solo el dueño — porque Server_OnCardDiscarded/CardDiscardedClientRpc
    /// nunca tocan esas listas para nadie, ni siquiera para observadores).
    /// </summary>
    private void Server_OnDeathPenaltyItemDiscarded(PlayerData player, CardData card, Vector3 startWorldPos)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || card == null) return;
        ItemDestroyedClientRpc(idx, card.cardId, startWorldPos);
    }

    [ClientRpc]
    private void ItemDestroyedClientRpc(int playerIndex, int cardId, Vector3 startWorldPos)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        var card = ResolveCard(cardId);
        if (player == null || card == null) return;
        GameManager.Instance.Network_MirrorItemDestroyed(player, card, startWorldPos);
    }

    /// <summary>
    /// Un objeto activo se usó (UseActiveItem/ResolveActiveItemWithTarget) — Server_OnCardPlayedGeneric
    /// ignora cualquier carta que no sea Loot, así que sin este mirror dedicado nadie remoto se
    /// enteraba de que quedó tapeado (isReady=false). El EFECTO en sí (p.ej. el +1 de ataque de
    /// Blood Lust) ya llega por su propio mirror (OnPlayerAttackChanged/OnMonsterAttackChanged);
    /// esto solo sincroniza el estado visual "usado" de la carta.
    /// </summary>
    private void Server_OnItemActivated(PlayerData player, CardData item)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || item == null) return;
        // counters/isReady van explícitos (no solo cardId) porque ResolveCard(cardId) del lado
        // del observador siempre arma una instancia NUEVA con counters=0 — sin esto, un objeto
        // de varias habilidades (The Bone) nunca sincronizaba su conteo de contadores a nadie
        // más que al servidor.
        ItemActivatedClientRpc(idx, item.cardId, item.counters, item.isReady, item.cardType == CardType.Soul);

        // Aviso visual (misma preview grande que ya se usa para "carta usada" de Loot) a los
        // demás jugadores — antes, activar un objeto no mostraba nada, nadie se enteraba de
        // QUÉ objeto se usó, solo veían el efecto (o ni eso) sin contexto.
        ItemUsedAnnounceClientRpc(idx, item.cardId);
        if (idx != LocalPlayerIndex)
        {
            ShowCardUsedAnnounce(idx, item, flyToDiscard: false);
        }
    }

    [ClientRpc]
    private void ItemUsedAnnounceClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        if (playerIndex == LocalPlayerIndex) return; // ya lo vio al hacer click en "Usar"
        var card = ResolveCard(cardId);
        if (card != null) ShowCardUsedAnnounce(playerIndex, card, flyToDiscard: false);
    }

    /// <summary>
    /// Un objeto PASIVO disparó su efecto solo (p.ej. Lazarus' Rags al morir) — a diferencia de
    /// un objeto activo, nadie hizo click en nada, así que ni siquiera el propio dueño lo vio
    /// venir. Se le muestra el aviso a TODOS, incluido el dueño (a diferencia de
    /// ItemUsedAnnounceClientRpc/CardUsedAnnounceClientRpc, que excluyen a quien ya actuó).
    /// </summary>
    private void Server_OnPassiveItemTriggered(PlayerData player, CardData item)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || item == null) return;
        PassiveItemTriggeredAnnounceClientRpc(idx, item.cardId);
        ShowCardUsedAnnounce(idx, item, flyToDiscard: false);
    }

    [ClientRpc]
    private void PassiveItemTriggeredAnnounceClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        var card = ResolveCard(cardId);
        if (card != null) ShowCardUsedAnnounce(playerIndex, card, flyToDiscard: false);
    }

    [ClientRpc]
    private void ItemActivatedClientRpc(int playerIndex, int cardId, int newCounters, bool newIsReady, bool isNowSoul)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        var item = FindOwnedActiveItem(player, cardId);
        if (item == null) return;
        GameManager.Instance.Network_MirrorItemActivated(player, item, newCounters, newIsReady, isNowSoul);
    }

    /// <summary>
    /// Un objeto activo se RECARGÓ (isReady false -> true), sea por el default (inicio del
    /// turno del dueño) o por rechargeAtEndOfOwnerTurn (Blood Lust, fin del turno del dueño).
    /// ProcessStartTurnEffects/ProcessEndTurnEffects corren SOLO en el servidor — sin este
    /// mirror, la carta se veía volteada (tapeada) para siempre en la pantalla de los demás
    /// jugadores, aunque el dueño ya la hubiera recargado en la suya.
    /// </summary>
    private void Server_OnItemRecharged(PlayerData player, CardData item)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || item == null) return;
        ItemRechargedClientRpc(idx, item.cardId);
    }

    [ClientRpc]
    private void ItemRechargedClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        var item = FindOwnedActiveItem(player, cardId);
        if (item == null) return;
        GameManager.Instance.Network_MirrorItemRecharged(player, item);
    }

    private void Server_OnPlayerHealthChanged(PlayerData p, int newHealth) => HealthChangedClientRpc(PlayerIndex(p), newHealth);
    private void Server_OnPlayerCoinsChanged(PlayerData p, int newCoins) => CoinsChangedClientRpc(PlayerIndex(p), newCoins);
    private void Server_OnPlayerAttackChanged(PlayerData p, int newAttack) => PlayerAttackChangedClientRpc(PlayerIndex(p), newAttack);
    // ============================================================
    // Sleight of Hand: el mazo se elige como objetivo (clic en el mazo); el dueño ve las cartas de su cima y devuelve el orden.
    // La sesión vive en el servidor (GameManager); aquí solo viajan las decisiones del dueño remoto.
    // ============================================================

    private ClientRpcParams? OwnerClientParams(PlayerData player)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || idx == LocalPlayerIndex) return null; // el host ya lo muestra localmente
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (!ownerClientId.HasValue) return null;
        return new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } };
    }

    private void Server_OnDeckCardsRevealed(PlayerData player, DeckType deck, List<CardData> cards)
    {
        var p = OwnerClientParams(player);
        if (!p.HasValue) return;
        var ids = new int[cards.Count];
        for (int i = 0; i < ids.Length; i++) ids[i] = cards[i].cardId;
        DeckCardsRevealedClientRpc((int)deck + (GameManager.Instance != null && GameManager.Instance.DeckPickOneActive ? 100 : 0), ids, p.Value);
    }

    // ---------------------------------------------------------------- Habitaciones

    private void Server_OnRoomChanged(CardData oldRoom, CardData newRoom, bool isInitial)
    {
        if (!IsServer || isInitial) return; // la inicial sale igual en todos los procesos (mazo sincronizado)
        RoomChangedClientRpc(newRoom != null ? newRoom.cardId : -1);
    }

    private void Server_OnRoomDeckReshuffled()
    {
        if (!IsServer) return;
        RoomDeckReshuffledClientRpc();
    }

    // ---- Trinkets (Loot que se vuelve objeto) ----

    private void Server_OnCurseFlight(PlayerData target, CardData curse, Vector3 start)
    {
        if (curse == null) return;
        CurseFlightClientRpc(PlayerIndex(target), curse.cardId, start);
    }

    [ClientRpc]
    private void CurseFlightClientRpc(int targetIdx, int cardId, Vector3 start)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorCurseFlight(gm.GetPlayer(targetIdx), ResolveCard(cardId), start);
    }

    private void Server_OnItemGained(PlayerData player, CardData card)
    {
        if (!IsServer || player == null || card == null) return;
        ItemGainedClientRpc(PlayerIndex(player), card.cardId);
    }

    [ClientRpc]
    private void ItemGainedClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        var card = ResolveCard(cardId);
        if (card == null) return;
        gm.Network_MirrorItemGained(gm.GetPlayer(playerIndex), card);
    }

    private void Server_OnItemTriggerSpentChanged(PlayerData player, CardData card)
    {
        if (!IsServer || player == null || card == null) return;
        ItemTriggerSpentClientRpc(PlayerIndex(player), card.cardId, card.triggerSpent);
    }

    [ClientRpc]
    private void ItemTriggerSpentClientRpc(int playerIndex, int cardId, bool spent)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorTriggerSpent(gm.GetPlayer(playerIndex), cardId, spent);
    }

    // Incubus: una carta sale de una mano sin ir al descarte (se intercambia o va sobre el mazo de Loot)
    private void Server_OnHandCardRemoved(PlayerData player, CardData card, int handIndex)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || card == null) return;
        HandCountChangedClientRpc(idx, player.hand.Count);
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (ownerClientId.HasValue)
        {
            var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } };
            HandCardRemovedClientRpc(idx, card.cardId, handIndex, targetParams); // al dueño le saca la carta real de su mano (sin vuelo al descarte)
        }
    }

    /// <summary>Una carta sale de la mano hacia otra mano o al mazo (Chaos, Incubus, Boomerang...): NO vuela al descarte.</summary>
    [ClientRpc]
    private void HandCardRemovedClientRpc(int playerIndex, int cardId, int handIndex, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        if (player == null) return;
        int idx = (handIndex >= 0 && handIndex < player.hand.Count && player.hand[handIndex] != null && player.hand[handIndex].cardId == cardId)
            ? handIndex
            : player.hand.FindIndex(c => c != null && c.cardId == cardId);
        if (idx >= 0) player.hand.RemoveAt(idx);
        RefreshMyHandVisual(playerIndex);
        GameManager.Instance.Network_MirrorHandCountChanged(playerIndex, player.hand.Count);
    }

    // Incubus: una carta entra a una mano sin salir del mazo (no se anima como robo)
    private void Server_OnHandCardGained(PlayerData player, CardData card)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || card == null) return;
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (ownerClientId.HasValue)
            HandCardGainedClientRpc(idx, card.cardId, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } });
        HandCountChangedClientRpc(idx, player.hand.Count);
    }

    [ClientRpc]
    private void HandCardGainedClientRpc(int playerIndex, int cardId, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        var card = ResolveCard(cardId);
        if (player == null || card == null) return;
        player.hand.Add(card);
        RefreshMyHandVisual(playerIndex);
        GameManager.Instance.Network_MirrorHandCountChanged(playerIndex, player.hand.Count);
    }

    // Incubus: una carta (dorso) vuela de la mano de un jugador a la de otro
    private void Server_OnHandToHandFlight(int fromIdx, int toIdx) => HandToHandFlightClientRpc(fromIdx, toIdx);

    [ClientRpc]
    private void HandToHandFlightClientRpc(int fromIdx, int toIdx)
    {
        if (IsServer) return; // el host ya la reprodujo localmente
        GameManager.Instance.PlayHandToHandFlight(fromIdx, toIdx);
    }

    // The Curse: una carta cambió entre un mazo y su descarte
    private void Server_OnPileMoved(int mode, int cardTypeInt, int cardId) => PileMovedClientRpc(mode, cardTypeInt, cardId);

    // Baby Haunt en la tienda: humo y vuelve al mazo de Tesoros
    private void Server_OnShopCurseBounce(int slot, int cardId) => ShopCurseBounceClientRpc(slot, cardId);

    private void Server_OnMonsterReturnToDeckFlight(int slot, int cardId) => MonsterReturnToDeckFlightClientRpc(slot, cardId);

    private void Server_OnFamineCountsChanged(int playerId, int loot, int abilities) { if (IsServer) FamineCountsClientRpc(playerId, loot, abilities); }

    private void Server_OnRoomDeniedPulse() { if (IsServer) RoomDeniedPulseClientRpc(); }

    [ClientRpc]
    private void RoomDeniedPulseClientRpc()
    {
        if (IsServer) return;
        if (RoomUI.Instance != null) RoomUI.Instance.PulseDenied();
    }

    private void Server_OnMirrorBuffChanged(int playerId, bool on) { if (IsServer && on) MirrorBuffClientRpc(playerId); }

    [ClientRpc]
    private void MirrorBuffClientRpc(int playerId)
    {
        if (IsServer) return;
        GameManager.Instance?.Network_MirrorMirrorBuff(playerId);
    }

    // ---------------- Chat: registro de la partida, mensajes y dar monedas

    private void Server_OnCoinsPaid(PlayerData p) { if (IsServer && IsSpawned && p != null) CoinsPaidClientRpc(p.playerId); }

    [ClientRpc]
    private void CoinsPaidClientRpc(int playerIndex)
    {
        if (IsServer) return;
        GameManager.Instance?.Network_MirrorCoinsPaid(playerIndex);
    }

    private void Server_OnActionDenied(int playerIndex) { if (IsServer && IsSpawned) ActionDeniedClientRpc(playerIndex); }

    [ClientRpc]
    private void ActionDeniedClientRpc(int playerIndex)
    {
        if (IsServer || LocalPlayerIndex != playerIndex) return;
        AudioManager.Play(GameManager.SfxDenied, 0.8f, 0f, 0.25f);
    }

    private void Server_OnGameLog(string line) { if (IsServer && IsSpawned) GameLogClientRpc(line); }

    [ClientRpc]
    private void GameLogClientRpc(string line)
    {
        if (IsServer) return;
        GameManager.Instance?.Network_MirrorGameLog(line);
    }

    /// <summary>Cliente: pide el historial del chat (lo anterior a que este cliente estuviera listo).</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RequestChatHistoryServerRpc(ServerRpcParams rpcParams = default)
    {
        SendChatHistory(new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { rpcParams.Receive.SenderClientId } } });
    }

    /// <summary>Servidor: manda el historial del chat (por defecto a todos los clientes; el host lo ignora).</summary>
    private void SendChatHistory(ClientRpcParams target = default)
    {
        var gm = GameManager.Instance;
        if (gm == null || !IsServer) return;
        var h = gm.ChatHistory;
        const int chunk = 30; // en partes, para no mandar un mensaje enorme
        if (h.Count == 0) { ChatHistoryClientRpc(new int[0], "", true, target); return; }
        for (int start = 0; start < h.Count; start += chunk)
        {
            int n = Mathf.Min(chunk, h.Count - start);
            var ps = new int[n];
            var ts = new string[n];
            for (int i = 0; i < n; i++) { ps[i] = h[start + i].player; ts[i] = h[start + i].text; }
            ChatHistoryClientRpc(ps, string.Join("\u001F", ts), start == 0, target); // un solo texto separado por \u001F (sin arreglos de strings en el RPC)
        }
    }

    [ClientRpc]
    private void ChatHistoryClientRpc(int[] players, string joined, bool first, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var texts = string.IsNullOrEmpty(joined) ? new string[0] : joined.Split('\u001F');
        GameManager.Instance?.Network_SetChatHistory(players, texts, first);
    }

    [ServerRpc(RequireOwnership = false)]
    public void SendChatServerRpc(string text, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var from)) return;
        GameManager.Instance.ServerBroadcastChat(from, text);
    }

    /// <summary>Servidor: el mensaje ya validado va a todos (el host incluido).</summary>
    internal void BroadcastChat(int playerIndex, string text) { if (IsServer) ChatClientRpc(playerIndex, text); }

    [ClientRpc]
    private void ChatClientRpc(int playerIndex, string text)
    {
        GameManager.Instance?.Network_MirrorChat(playerIndex, text);
    }

    [ServerRpc(RequireOwnership = false)]
    public void GiveCoinsServerRpc(int toIndex, int amount, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var from)) return;
        var gm = GameManager.Instance;
        gm.GiveCoins(from, gm.GetPlayer(toIndex), amount);
    }

    private void Server_OnSocialGoalsChanged(int packed) { if (IsServer) SocialGoalsClientRpc(packed); }

    [ClientRpc]
    private void SocialGoalsClientRpc(int packed)
    {
        if (IsServer) return;
        GameManager.Instance?.Network_MirrorSocialGoals(packed);
    }

    [ClientRpc]
    private void FamineCountsClientRpc(int playerId, int loot, int abilities)
    {
        if (IsServer) return;
        GameManager.Instance?.Network_MirrorFamineCounts(playerId, loot, abilities);
    }

    [ClientRpc]
    private void MonsterReturnToDeckFlightClientRpc(int slot, int cardId)
    {
        if (IsServer) return;
        GameManager.Instance?.PlayMonsterReturnToDeckLocal(slot, ResolveCard(cardId));
    }

    [ClientRpc]
    private void ShopCurseBounceClientRpc(int slot, int cardId)
    {
        if (IsServer) return;
        GameManager.Instance?.PlayShopCurseBounceLocal(slot, ResolveCard(cardId));
    }

    [ClientRpc]
    private void PileMovedClientRpc(int mode, int cardTypeInt, int cardId)
    {
        if (IsServer) return;
        var c = ResolveCard(cardId);
        if (c != null) GameManager.Instance.Network_MirrorPileMoved(mode, cardTypeInt, c);
    }

    private void Server_OnCardDecisionChanged(PlayerData player, CardData card, bool open)
    {
        if (!IsServer || player == null) return;
        int kind = GameManager.Instance.CardDecisionKind;
        // Manos de Incubus, carta que se descarta/pone encima, cima de un mazo mirada: solo las ve quien activa el efecto
        bool privateKind = (kind >= 8 && kind <= 14) || kind == 17 || kind == GameManager.KindSmartFly; // Smart Fly: solo él mira la cima // 17: Guppy's Head (mano de quien da la carta)
        if (!open || !privateKind || NetworkManager.Singleton == null)
        {
            CardDecisionClientRpc(open, PlayerIndex(player), card != null ? card.cardId : -1, kind, GameManager.Instance.CardDecisionOptionIds);
            return;
        }
        var owner = GetClientIdForPlayerIndex(PlayerIndex(player));
        var others = new List<ulong>();
        foreach (var cid in NetworkManager.Singleton.ConnectedClientsIds) if (!owner.HasValue || cid != owner.Value) others.Add(cid);
        if (owner.HasValue)
            CardDecisionClientRpc(true, PlayerIndex(player), card != null ? card.cardId : -1, kind, GameManager.Instance.CardDecisionOptionIds, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { owner.Value } } });
        if (others.Count > 0)
            CardDecisionClientRpc(true, PlayerIndex(player), -1, kind, new int[0], new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = others.ToArray() } });
    }

    [ClientRpc]
    private void CardDecisionClientRpc(bool open, int playerIndex, int cardId, int kind, int[] optionIds, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        List<CardData> options = null;
        List<PlayerData> playerOptions = null;
        List<KeyValuePair<PlayerData, CardData>> itemOptions = null;
        if (optionIds != null && optionIds.Length > 0)
        {
            if (kind == 1 || kind == 2 || kind == 16 || kind == GameManager.KindDevilDestroy || kind == GameManager.KindDevilSteal || kind == GameManager.KindLemegetonDestroy
                || kind == GameManager.KindContractDestroy || kind == GameManager.KindContractSteal || kind == GameManager.KindChaosDestroyItem
                || kind == GameManager.KindDecoySwap || kind == GameManager.KindDiplopiaPick
                || kind == GameManager.KindGlassCannon || kind == GameManager.KindFingerMine || kind == GameManager.KindFingerTheirs
                || kind == GameManager.KindMonstrosTooth || kind == GameManager.KindModelingClay
                || kind == GameManager.KindDetonatorVote || kind == GameManager.KindPayToPlay || kind == GameManager.KindRestock || kind == GameManager.KindPlacebo
                || kind == GameManager.KindShadowItem || kind == GameManager.KindD20Item || kind == GameManager.KindVoidShop || kind == GameManager.KindCapriciousShop || kind == GameManager.KindSpindownItem || kind == GameManager.KindSpindownShop || kind == GameManager.KindGlitchShop || kind == GameManager.KindDeadHandSteal || kind == GameManager.KindEdensBlessing || kind == GameManager.KindHeavyHead || kind == GameManager.KindShadowOfWar || kind == GameManager.KindDivorceItem || kind == GameManager.KindGameBreakingBug || kind == GameManager.KindHourglass || kind == GameManager.KindDeadWeight || kind == GameManager.KindAbyss)
            {
                itemOptions = new List<KeyValuePair<PlayerData, CardData>>();
                bool missing = false;
                foreach (var id in optionIds)
                {
                    if (id < 0) continue; // < 0: slots de la tienda (The Devil)
                    var kv = gm.DecodeItemOption(id);
                    // Un objeto que este cliente no encuentra deja su lugar vacío: antes se saltaba y todos los índices siguientes quedaban
                    // corridos (se elegía Sack Head y el servidor recargaba OTRO objeto)
                    if (kv.Key == null || kv.Value == null) { missing = true; kv = new KeyValuePair<PlayerData, CardData>(null, null); }
                    itemOptions.Add(kv);
                }
                if (missing && playerIndex == LocalPlayerIndex)
                {
                    Debug.LogWarning("[NetworkGameBridge] Una opción de objeto no existe en este cliente: se piden los objetos reales.");
                    RequestMyCardsResync();
                }
            }
            else if (kind == 4 || kind == GameManager.KindPlaceboAbility)
            {
                // opciones de texto: no hay lista de cartas/jugadores, solo (conjunto, extra)
            }
            else if (kind == 3 || kind == 5 || kind == 6 || kind == 7 || kind == 15 || kind == 18 || kind == GameManager.KindJudgementPlayer || kind == GameManager.KindChaosKillPlayer || kind == GameManager.KindShovelPlayer || kind == GameManager.KindRazorBlade || kind == GameManager.KindD4Player || kind == GameManager.KindTwoOfClubs || kind == GameManager.KindDeathKill || kind == GameManager.KindDankGlobin || kind == GameManager.KindGreedling || kind == GameManager.KindGreedRichest || kind == GameManager.KindMulliboom || kind == GameManager.KindMomsEye || kind == GameManager.KindRingOfFlies || kind == GameManager.KindWizoob || kind == GameManager.KindLambPlayer || kind == GameManager.KindConjoinedKill || kind == GameManager.KindDivorcePlayer || kind == GameManager.KindAthamePlayer || kind == GameManager.KindAdmirationPlayer
                || kind == GameManager.KindSoulbondPlayer || kind == GameManager.KindSiblingPlayer || kind == GameManager.KindClassicPlayer || kind == GameManager.KindVirtuesPlayer
                || kind == GameManager.KindBonusSoulPlayer)
            {
                playerOptions = new List<PlayerData>();
                foreach (var id in optionIds) playerOptions.Add(gm.GetPlayer(id)); // en este caso los ids son índices de jugador
            }
            else
            {
                options = new List<CardData>();
                foreach (var id in ((kind == 14 || kind == GameManager.KindViewHand || kind == GameManager.KindDeadBirdHand || kind == GameManager.KindGoatHead) ? optionIds.Skip(1) : optionIds)) { var oc = id >= 0 ? ResolveCard(id) : null; if (oc != null) options.Add(oc); }
            }
        }
        gm.Network_MirrorCardDecision(gm.GetPlayer(playerIndex), cardId >= 0 ? ResolveCard(cardId) : null, open, kind, options, playerOptions, itemOptions, optionIds);
    }

    [ServerRpc(RequireOwnership = false)]
    public void AnswerCardDecisionServerRpc(bool yes, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        GameManager.Instance.AnswerCardDecision(player, yes);
    }

    [ServerRpc(RequireOwnership = false)]
    public void AnswerCardPickServerRpc(int index, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        GameManager.Instance.AnswerCardPick(player, index);
    }

    [ServerRpc(RequireOwnership = false)]
    public void AnswerCardPickListServerRpc(int[] order, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        GameManager.Instance.AnswerCardPickList(player, order);
    }

    private void Server_OnLootDealVisual(PlayerData player)
    {
        if (!IsServer || player == null) return;
        LootDealVisualClientRpc(PlayerIndex(player)); // los demás ven volar el dorso de la carta hacia ese jugador
    }

    [ClientRpc]
    private void LootDealVisualClientRpc(int playerIndex)
    {
        if (IsServer || playerIndex == LocalPlayerIndex) return; // mi propia carta ya vuela por CardDrawnFullClientRpc
        GameManager.Instance.FlyLootCardVisual(GameManager.Instance.GetPlayer(playerIndex));
    }

    private void Server_OnRoomPromptChanged(PlayerData player, bool open)
    {
        if (!IsServer || player == null) return;
        RoomPromptClientRpc(open, PlayerIndex(player)); // a todos: el dueño ve Sí/No, los demás un aviso de espera (el host lo maneja con su UI local)
    }

    [ClientRpc]
    private void RoomChangedClientRpc(int cardId)
    {
        if (IsServer) return;
        var card = cardId >= 0 ? ResolveCard(cardId) : null;
        GameManager.Instance.Network_MirrorRoomChanged(card);
    }

    [ClientRpc]
    private void RoomDeckReshuffledClientRpc()
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorRoomDeckReshuffled();
    }

    [ClientRpc]
    private void RoomPromptClientRpc(bool open, int promptPlayerIndex)
    {
        if (IsServer) return;
        if (!open) { RoomChangePromptUI.Instance?.Hide(); return; }
        var gm = GameManager.Instance;
        string roomName = gm.CurrentRoom != null ? gm.CurrentRoom.cardName : "";
        if (promptPlayerIndex == LocalPlayerIndex) RoomChangePromptUI.Instance?.Show(roomName);
        else RoomChangePromptUI.Instance?.ShowWaiting(gm.GetPlayer(promptPlayerIndex)?.playerName ?? "Otro jugador");
    }

    [ServerRpc(RequireOwnership = false)]
    public void RequestRoomAbilityServerRpc(int abilityIndex, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        GameManager.Instance.RequestUseRoomAbility(player, abilityIndex);
    }

    [ServerRpc(RequireOwnership = false)]
    public void AnswerChangeRoomServerRpc(bool yes, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        GameManager.Instance.AnswerRoomChange(player, yes);
    }

    private void Server_OnDeckPeekAnnounce(PlayerData player, int deckIndex, bool on, int cardId)
    {
        DeckPeekAnnounceClientRpc(PlayerIndex(player), deckIndex, on, cardId);
    }

    [ClientRpc]
    private void DeckCardsRevealedClientRpc(int deck, int[] cardIds, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var cards = new List<CardData>();
        foreach (var id in cardIds)
        {
            var c = ResolveCard(id);
            if (c != null) cards.Add(c);
        }
        if (DeckRearrangeUI.Instance != null) DeckRearrangeUI.Instance.ShowOrder((DeckType)(deck % 100), cards, deck >= 100);
    }

    [ClientRpc]
    private void DeckPeekAnnounceClientRpc(int playerIndex, int deckIndex, bool on, int cardId)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p != null) GameManager.Instance.ShowDeckPeekMessageLocal(p, deckIndex, on, cardId >= 0 ? ResolveCard(cardId) : null);
        if (!on && DeckRearrangeUI.Instance != null) DeckRearrangeUI.Instance.Hide();
    }

    [ServerRpc(RequireOwnership = false)]
    public void SubmitDeckOrderServerRpc(int[] order, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var sender)) return;
        var gm = GameManager.Instance;
        if (gm == null || gm.DeckRearrangePlayer != sender) return;
        gm.SubmitDeckOrder(order);
    }

    // Yum Heart: escudo de "prevenir la próxima instancia de daño" (corazón azul en jugador / monstruo)
    private void Server_OnDamageShieldChanged(PlayerData p, CardData monster, bool on)
    {
        int pIdx = p != null ? PlayerIndex(p) : -1;
        int slotIdx = -1;
        if (monster != null && MonsterSlotManager.Instance != null)
        {
            slotIdx = MonsterSlotManager.Instance.GetAllSlots().FindIndex(s => s != null && s.HasMonster() && s.GetMonsterData() == monster);
        }
        if (pIdx < 0 && slotIdx < 0) return;
        DamageShieldClientRpc(pIdx, slotIdx, on);
    }

    [ClientRpc]
    private void DamageShieldClientRpc(int playerIndex, int monsterSlotIndex, bool on)
    {
        if (IsServer) return;
        PlayerData p = playerIndex >= 0 ? GameManager.Instance.GetPlayer(playerIndex) : null;
        CardData monster = null;
        if (monsterSlotIndex >= 0 && MonsterSlotManager.Instance != null)
        {
            var slots = MonsterSlotManager.Instance.GetAllSlots();
            if (monsterSlotIndex < slots.Count && slots[monsterSlotIndex] != null && slots[monsterSlotIndex].HasMonster())
                monster = slots[monsterSlotIndex].GetMonsterData();
        }
        GameManager.Instance.Network_MirrorDamageShield(p, monster, on);
    }

    private void Server_OnMonsterAttackChanged(CardData monsterCard)
    {
        if (monsterCard == null || MonsterSlotManager.Instance == null) return;
        var slots = MonsterSlotManager.Instance.GetAllSlots();
        int slotIndex = slots.FindIndex(s => s != null && s.HasMonster() && s.GetMonsterData() == monsterCard);
        if (slotIndex < 0) return;
        MonsterAttackChangedClientRpc(slotIndex, monsterCard.attackDamage);
    }
    private void Server_OnMonsterDiceChanged(CardData monsterCard)
    {
        if (monsterCard == null || MonsterSlotManager.Instance == null) return;
        var slots = MonsterSlotManager.Instance.GetAllSlots();
        int slotIndex = slots.FindIndex(s => s != null && s.HasMonster() && s.GetMonsterData() == monsterCard);
        if (slotIndex < 0) return;
        MonsterDiceChangedClientRpc(slotIndex, monsterCard.diceRequirement);
    }

    [ClientRpc]
    private void MonsterDiceChangedClientRpc(int slotIndex, int newDice)
    {
        if (IsServer) return;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null || slotIndex < 0 || slotIndex >= slots.Count) return;
        var slot = slots[slotIndex];
        if (slot != null && slot.HasMonster()) GameManager.Instance.Network_MirrorMonsterDiceChanged(slot.GetMonsterData(), newDice);
    }

    private void Server_OnSoulCollected(PlayerData p, CardData c) => SoulCollectedClientRpc(PlayerIndex(p), c?.cardId ?? -1);
    private void Server_OnSoulLost(PlayerData p, CardData c) { if (IsServer) SoulLostClientRpc(PlayerIndex(p), c?.cardId ?? -1); }
    private void Server_OnDeathPenaltyStatus(PlayerData p, bool active) { if (IsServer) DeathPenaltyStatusClientRpc(PlayerIndex(p), active); }

    [ClientRpc]
    private void DeathPenaltyStatusClientRpc(int playerIndex, bool active)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.ShowDeathPenaltyStatusLocal(gm.GetPlayer(playerIndex), active);
    }
    private void Server_OnPlayerDamaged(PlayerData p) => PlayerDamagedClientRpc(PlayerIndex(p));
    private void Server_OnPlayerDied(PlayerData p) => PlayerDiedClientRpc(PlayerIndex(p));
    private void Server_OnPlayerWon(PlayerData p) => PlayerWonClientRpc(PlayerIndex(p));
    private void Server_OnRollSourcePreview(int cardId) { if (IsServer) RollSourcePreviewClientRpc(cardId); }

    [ClientRpc]
    private void RollSourcePreviewClientRpc(int cardId)
    {
        if (IsServer) return;
        GameManager.Instance?.ShowRollSourcePreviewLocal(ResolveCard(cardId));
    }

    private void Server_OnDiceRolled(int value)
    {
        DiceRolledClientRpc(value);

        // Igual que con las cartas de Loot (ShowCardUsedAnnounce), pero para combate: cada vez
        // que se tira el dado contra un monstruo, mostrarle a los DEMÁS jugadores (no a quien
        // ataca, que ya ve su propio tablero) una preview de ese monstruo — antes solo el
        // atacante veía contra qué estaba tirando.
        // Solo durante el combate y contra el MISMO monstruo atacado: una tirada fuera de combate (p. ej. la de Rag Man al morir)
        // mostraba el monstruo que había quedado en ese espacio (Pooter)
        var gmc = GameManager.Instance;
        if (_serverCombatSlot != null && _serverCombatSlot.HasMonster() && gmc != null && gmc.IsInCombatNow
            && (_serverCombatMonsterAtStart == null || _serverCombatSlot.GetMonsterData() == _serverCombatMonsterAtStart))
        {
            var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            int slotIndex = slots != null ? slots.IndexOf(_serverCombatSlot) : -1;
            if (slotIndex >= 0)
            {
                int attackerIdx = PlayerIndex(_serverCombatPlayer);
                ShowCombatMonsterPreviewClientRpc(attackerIdx, slotIndex);
                if (attackerIdx != LocalPlayerIndex)
                {
                    ShowCombatMonsterPreviewLocally(slotIndex);
                }
            }
        }
    }

    private Coroutine _monsterPreviewHideRoutine;
    private const float MonsterPreviewDurationSeconds = 3f;

    [ClientRpc]
    private void ShowCombatMonsterPreviewClientRpc(int attackerPlayerIndex, int slotIndex)
    {
        if (IsServer) return;
        if (attackerPlayerIndex == LocalPlayerIndex) return; // yo soy quien ataca, ya veo mi propio tablero
        ShowCombatMonsterPreviewLocally(slotIndex);
    }

    private void ShowCombatMonsterPreviewLocally(int slotIndex)
    {
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null || slotIndex < 0 || slotIndex >= slots.Count) return;
        var slot = slots[slotIndex];
        if (slot == null || !slot.HasMonster() || CardPreviewUI.Instance == null) return;
        if (slot.IsRoomSlot) return; // Gus: su vista previa de habitación es grande y taparía el dado y la cadena de quienes miran

        CardPreviewUI.Instance.ShowMonster(slot);
        if (_monsterPreviewHideRoutine != null) StopCoroutine(_monsterPreviewHideRoutine);
        _monsterPreviewHideRoutine = StartCoroutine(HideMonsterPreviewAfterDelay());
    }

    private System.Collections.IEnumerator HideMonsterPreviewAfterDelay()
    {
        yield return new WaitForSecondsRealtime(MonsterPreviewDurationSeconds);
        CardPreviewUI.Instance?.HidePreview();
        _monsterPreviewHideRoutine = null;
    }
    private void Server_OnTurnTimerUpdated(float remaining, float total) => TurnTimerUpdatedClientRpc(remaining, total);
    private void Server_OnTurnTimerExpired() => TurnTimerExpiredClientRpc();

    private void Server_OnShopUpdated(List<CardData> shop)
    {
        var ids = shop.Select(c => c?.cardId ?? -1).ToArray();
        ShopUpdatedClientRpc(ids);
    }

    private void Server_OnTreasurePurchased(PlayerData p, CardData c, int slot)
    {
        int idx = PlayerIndex(p);
        // El host también observa la compra si NO fue él quien la hizo (misma idea que
        // ShowCardUsedAnnounce para Loot): la propia compra del comprador ya tiene su animación
        // local (AnimateShopPurchaseToPlayer / TreasureDeckUI.AnimatePurchaseToPlayer), esto es
        // solo para que los DEMÁS vean de dónde salió el tesoro.
        if (idx != LocalPlayerIndex && slot != -1) // -1 (compra de la cima): el servidor ya reproduce el revelado en TryBuyFromTreasureDeck
        {
            GameManager.Instance?.AnimateTreasurePurchaseObserved(c, p, slot);
        }
        TreasurePurchasedClientRpc(idx, c?.cardId ?? -1, slot);
    }

    // Servidor: referencia al monstruo que estaba en el slot AL EMPEZAR este combate, para
    // poder detectar en Server_OnCombatEnded si el combate terminó derrotándolo (y por lo
    // tanto corresponde reproducir el vuelo al descarte en los demás clientes) sin confundirlo
    // con la cima del mazo de descarte de un combate anterior no relacionado.
    private CardData _serverCombatMonsterAtStart;

    private void Server_OnMonsterSlotContentChanged(MonsterSlot slot)
    {
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return;
        SendMonsterSlotStacks(slots);
        // El cliente reconstruye la carta desde su asset (vida/ataque/dado de fábrica): si el monstruo visible ya tenía daño o
        // bufos (p.ej. vuelve a verse tras quitarse un evento que lo tapaba), se le mandan sus valores reales
        for (int i = 0; i < slots.Count; i++)
        {
            var sl = slots[i];
            if (sl == null || !sl.HasMonster()) continue;
            var m = sl.GetMonsterData();
            var so = m.sourceScriptableObject;
            if (so == null || m.health != so.health) MonsterHealthSnapshotClientRpc(i, m.health);
            if (so == null || m.attackDamage != so.attackDamage) MonsterAttackChangedClientRpc(i, m.attackDamage);
            if (so == null || m.diceRequirement != so.diceRequirement) MonsterDiceChangedClientRpc(i, m.diceRequirement);
        }
    }

    // ============================================================
    // Penalizaciones de muerte: BeginLootDiscardSelection/BeginItemDiscardSelection corren
    // siempre en el servidor (ApplyDeathPenaltiesRoutine es parte de la simulación real); si el
    // jugador que tiene que elegir qué descartar no es el local del servidor, hay que avisarle
    // a SU cliente para que muestre la UI y espere el click ahí, no en la pantalla del host.
    // ============================================================

    private void Server_OnLootDiscardSelectionBegan(PlayerData player)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || idx == LocalPlayerIndex) return; // el host ya la mostró localmente
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (!ownerClientId.HasValue) return;
        var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } };
        BeginRemoteLootDiscardSelectionClientRpc(GameManager.Instance.LootDiscardNeeded, GameManager.Instance.LootPromptKind, targetParams);
    }

    [ClientRpc]
    private void BeginRemoteLootDiscardSelectionClientRpc(int count, int promptKind, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var myPlayer = GameManager.Instance.GetPlayer(LocalPlayerIndex);
        if (myPlayer == null) return;
        GameManager.Instance.ApplyRemoteLootDiscardSelectionPending(myPlayer, count, promptKind);
    }

    private void Server_OnPlayerDiscardingNotice(PlayerData player, bool on) => DiscardingNoticeClientRpc(PlayerIndex(player), on, GameManager.Instance.DiscardNoticeChoosing);

    [ClientRpc]
    private void DiscardingNoticeClientRpc(int idx, bool on, bool choosing)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorDiscardingNotice(GameManager.Instance.GetPlayer(idx), on, choosing);
    }

    /// <summary>Descarte libre (Goat Head): quien elige pulsó "Listo".</summary>
    [ServerRpc(RequireOwnership = false)]
    public void FinishLootDiscardSelectionServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!clientIdToPlayerIndex.TryGetValue(rpcParams.Receive.SenderClientId, out var idx)) return;
        var gm = GameManager.Instance;
        gm.FinishOpenLootDiscardSelection(gm.GetPlayer(idx));
    }

    [ServerRpc(RequireOwnership = false)]
    public void SubmitLootDiscardSelectionServerRpc(int cardId, ServerRpcParams rpcParams = default)
    {
        if (!clientIdToPlayerIndex.TryGetValue(rpcParams.Receive.SenderClientId, out var idx)) return;
        var expectedPlayer = GameManager.Instance.GetLootSelectionPlayer();
        // Solo el jugador que realmente está eligiendo (el que está muriendo) puede confirmar
        // su propia selección — evita que otro cliente confirme por él.
        if (expectedPlayer == null || expectedPlayer.playerId != idx) return;
        var card = expectedPlayer.hand.Find(c => c != null && c.cardId == cardId && c.cardType == CardType.Loot);
        if (card == null)
        {
            // La mano del cliente no coincide con la del servidor (carta fantasma): se le corrige la mano y vuelve a elegir.
            // Antes se ignoraba en silencio y el servidor se quedaba esperando para siempre.
            Debug.LogWarning($"[NetworkGameBridge] Descarte de Loot rechazado: el jugador {idx} eligió cardId={cardId}, que no está en su mano del servidor. Se resincroniza y se repite la elección.");
            Server_ResyncPlayerCards(expectedPlayer);
            Server_OnLootDiscardSelectionBegan(expectedPlayer);
            return;
        }
        GameManager.Instance.ConfirmLootDiscardSelection(card);
    }

    /// <summary>Corrige en el cliente dueño su mano y sus objetos con los del servidor (por si quedó una carta fantasma o duplicada).</summary>
    /// <summary>Cliente: pide al servidor su mano y objetos reales (la mano que ve no coincide con los datos).</summary>
    public void RequestMyCardsResync()
    {
        if (!IsSpawned || IsServer) return;
        if (Time.unscaledTime - _lastResyncAsk < 2f) return;
        _lastResyncAsk = Time.unscaledTime;
        RequestCardsResyncServerRpc();
    }
    private float _lastResyncAsk = -10f;

    [ServerRpc(RequireOwnership = false)]
    private void RequestCardsResyncServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        Debug.Log($"[NetworkGameBridge] {player.playerName} pidió corregir su mano y objetos.");
        Server_ResyncPlayerCards(player);
    }

    private void Server_ResyncPlayerCards(PlayerData player)
    {
        int idx = PlayerIndex(player);
        if (!IsServer || idx < 0 || idx == LocalPlayerIndex) return;
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (!ownerClientId.HasValue) return;
        int[] Ids(System.Collections.Generic.List<CardData> l) { var r = new System.Collections.Generic.List<int>(); foreach (var c in l) if (c != null) r.Add(c.cardId); return r.ToArray(); }
        PlayerCardsResyncClientRpc(idx, Ids(player.hand), Ids(player.activeItems), Ids(player.passiveItems),
            new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } });
    }

    [ClientRpc]
    private void PlayerCardsResyncClientRpc(int playerIndex, int[] hand, int[] active, int[] passive, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        var p = gm.GetPlayer(playerIndex);
        if (p == null) return;
        // Reutiliza las instancias que ya tiene (conservan contadores/estado) y crea solo las que faltan
        System.Collections.Generic.List<CardData> Rebuild(System.Collections.Generic.List<CardData> current, int[] ids)
        {
            var pool = new System.Collections.Generic.List<CardData>(current);
            var result = new System.Collections.Generic.List<CardData>();
            foreach (var id in ids)
            {
                int k = pool.FindIndex(c => c != null && c.cardId == id);
                if (k >= 0) { result.Add(pool[k]); pool.RemoveAt(k); }
                else { var c = ResolveCard(id); if (c != null) result.Add(c); }
            }
            return result;
        }
        var newHand = Rebuild(p.hand, hand);
        var newActive = Rebuild(p.activeItems, active);
        var newPassive = Rebuild(p.passiveItems, passive);
        p.hand.Clear(); p.hand.AddRange(newHand);
        p.activeItems.Clear(); p.activeItems.AddRange(newActive);
        p.passiveItems.Clear(); p.passiveItems.AddRange(newPassive);
        RefreshMyHandVisual(playerIndex);
        gm.Network_MirrorHandCountChanged(playerIndex, p.hand.Count);
        gm.Network_MirrorItemsResynced(p);
    }

    private void Server_OnItemDiscardSelectionBegan(PlayerData player)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || idx == LocalPlayerIndex) return;
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (!ownerClientId.HasValue) return;
        var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } };
        BeginRemoteItemDiscardSelectionClientRpc(targetParams);
    }

    [ClientRpc]
    private void BeginRemoteItemDiscardSelectionClientRpc(ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var myPlayer = GameManager.Instance.GetPlayer(LocalPlayerIndex);
        if (myPlayer == null) return;
        GameManager.Instance.ApplyRemoteItemDiscardSelectionPending(myPlayer);
    }

    [ServerRpc(RequireOwnership = false)]
    public void SubmitItemDiscardSelectionServerRpc(int cardId, ServerRpcParams rpcParams = default)
    {
        if (!clientIdToPlayerIndex.TryGetValue(rpcParams.Receive.SenderClientId, out var idx)) return;
        var expectedPlayer = GameManager.Instance.GetItemSelectionPlayer();
        if (expectedPlayer == null || expectedPlayer.playerId != idx) return;
        CardData item = expectedPlayer.activeItems.Find(c => c != null && c.cardId == cardId)
            ?? expectedPlayer.passiveItems.Find(c => c != null && c.cardId == cardId);
        if (item == null)
        {
            Debug.LogWarning($"[NetworkGameBridge] Descarte de objeto rechazado: el jugador {idx} eligió cardId={cardId}, que no tiene en el servidor. Se resincroniza y se repite la elección.");
            Server_ResyncPlayerCards(expectedPlayer);
            Server_OnItemDiscardSelectionBegan(expectedPlayer);
            return;
        }
        GameManager.Instance.ConfirmItemDiscardSelection(item);
    }

    /// <summary>
    /// La resolución interactiva (submit de arriba) ya limpia la UI del cliente por su cuenta
    /// justo después de mandar el ServerRpc. Esto solo cubre el caso en que nadie eligió a
    /// tiempo y el servidor resolvió por timeout — sin avisarle al cliente afectado, su overlay
    /// de "elige qué descartar" se quedaría abierto para siempre aunque el servidor ya haya
    /// seguido adelante.
    /// </summary>
    private void Server_OnLootDiscardSelectionTimedOut(PlayerData player)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || idx == LocalPlayerIndex) return;
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (!ownerClientId.HasValue) return;
        var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } };
        ClearRemoteLootDiscardSelectionClientRpc(targetParams);
    }

    [ClientRpc]
    private void ClearRemoteLootDiscardSelectionClientRpc(ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        GameManager.Instance.ClearLocalLootDiscardSelectionUIOnly();
    }

    private void Server_OnItemDiscardSelectionTimedOut(PlayerData player)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || idx == LocalPlayerIndex) return;
        var ownerClientId = GetClientIdForPlayerIndex(idx);
        if (!ownerClientId.HasValue) return;
        var targetParams = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { ownerClientId.Value } } };
        ClearRemoteItemDiscardSelectionClientRpc(targetParams);
    }

    [ClientRpc]
    private void ClearRemoteItemDiscardSelectionClientRpc(ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        GameManager.Instance.ClearLocalItemDiscardSelectionUIOnly();
    }

    private void Server_OnCombatStarted(PlayerData p, MonsterSlot slot)
    {
        _serverCombatPlayer = p;
        _serverCombatSlot = slot;
        _serverCombatMonsterAtStart = (slot != null && slot.HasMonster()) ? slot.GetMonsterData() : null;
        _lastKnownMonsterHealth = int.MinValue;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        int slotIndex = slots != null ? slots.IndexOf(slot) : -1;

        // Si el combate arrancó porque se colocó un overlay desde el mazo de Monstruos
        // (GameManager.ConfirmDeckOverlayPlacement -> MonsterSlotManager.PlaceOverlayMonster),
        // ese cambio de contenido del slot nunca se avisó a los demás clientes por su cuenta —
        // hasta ahora el único snapshot se mandaba recién al TERMINAR el combate. Mandar uno
        // también acá cierra la ventana en la que un observador seguía viendo el monstruo viejo
        // mientras el combate ya estaba en curso contra el nuevo.
        if (slots != null)
        {
            SendMonsterSlotStacks(slots);
        }

        CombatStartedClientRpc(PlayerIndex(p), slotIndex);
    }

    private void Server_OnCombatEnded(PlayerData p, MonsterSlot slot)
    {
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        int slotIndex = (slot != null && slots != null) ? slots.IndexOf(slot) : -1;

        // ¿Este combate terminó derrotando al monstruo (sin almas, así que fue al descarte)?
        // GameManager.DiscardMonster ya reprodujo el vuelo LOCALMENTE en el servidor/host; esto
        // solo replica el mismo vuelo en los demás clientes, mandado ANTES del snapshot que
        // reemplaza el contenido del slot (más abajo), para no depender de que el cliente
        // todavía "vea" el monstruo derrotado — solo necesita la posición del slot (que no
        // cambia) y el cardId, ambos ya disponibles acá.
        // (el vuelo ya se replica con GameManager.OnMonsterDiscardFlight, para cualquier descarte de monstruo, no solo los de combate)
        _serverCombatMonsterAtStart = null;

        _serverCombatPlayer = null;
        _serverCombatSlot = null;
        CombatEndedClientRpc(PlayerIndex(p), slotIndex);

        // Red de seguridad: el combate puede haber descartado ítems (penalización de
        // muerte) o al propio monstruo, y si el jugador involucrado no es el del host esos
        // descartes nunca disparan la animación local que desbloquea la pila (mismo
        // problema que con Loot en RequestPlayCardServerRpc). Forzar a que ninguna quede
        // trabada tras cada combate, cueste lo que cueste.
        GameManager.Instance.ForceClearDiscardSuppression(CardType.Loot);
        GameManager.Instance.ForceClearDiscardSuppression(CardType.Treasure);
        GameManager.Instance.ForceClearDiscardSuppression(CardType.Monster);

        // El combate puede haber derrotado al monstruo (rellenado el slot con uno nuevo) o
        // haber revelado un monstruo del mazo (ataque al tope). No hay un evento granular
        // para "cambió el contenido de un slot", así que se manda una foto de todos los
        // slots tal como quedaron; el cliente solo reconstruye los que realmente cambiaron.
        if (slots != null)
        {
            SendMonsterSlotStacks(slots);
        }
    }

    // ---- Handlers en el cliente (todos se ignoran en el host: ya vivió el resultado real) ----

    [ClientRpc] private void PhaseChangedClientRpc(int phase) { if (IsServer) return; GameManager.Instance.Network_MirrorPhase((GamePhase)phase); }
    [ClientRpc]
    private void PhaseBeatClientRpc(int phase)
    {
        var gm = GameManager.Instance;
        if (IsServer || gm == null || gm.SetupIntroRunning || gm.GetCurrentPhase() == (GamePhase)phase) return;
        Debug.Log($"[NetworkGameBridge][DIAG] Fase desincronizada ({gm.GetCurrentPhase()} ≠ {(GamePhase)phase} del host): se corrige");
        gm.Network_MirrorPhase((GamePhase)phase);
    }
    [ClientRpc] private void TurnChangedClientRpc(int playerIndex) { if (IsServer) return; GameManager.Instance.Network_MirrorTurn(playerIndex); }
    [ClientRpc] private void DiceRolledClientRpc(int value) { if (IsServer) return; GameManager.Instance.Network_MirrorDiceRolled(value); }
    private void Server_OnMultiDiceRolled(int sides, int[] vals) { if (IsServer) MultiDiceRolledClientRpc(sides, vals); }
    /// <summary>Boss Rush!: la carta revelada sobre el mazo de monstruos (-1 = se quita).</summary>
    private void Server_OnMonsterDeckReveal(int cardId) { if (IsServer) MonsterDeckRevealClientRpc(cardId); }
    [ClientRpc] private void MonsterDeckRevealClientRpc(int cardId) { if (IsServer) return; GameManager.Instance.Network_MirrorMonsterDeckReveal(cardId >= 0 ? ResolveCard(cardId) : null); }
    /// <summary>Mutant Spider: los 4 dados se animan a la vez en cada cliente.</summary>
    [ClientRpc] private void MultiDiceRolledClientRpc(int sides, int[] vals) { if (IsServer) return; GameManager.Instance.Network_MirrorMultiDice(sides, vals); }
    [ClientRpc] private void TurnTimerUpdatedClientRpc(float remaining, float total) { if (IsServer) return; GameManager.Instance.Network_MirrorTimerUpdated(remaining, total); }
    [ClientRpc] private void TurnTimerExpiredClientRpc() { if (IsServer) return; GameManager.Instance.Network_MirrorTimerExpired(); }

    [ClientRpc]
    private void CardDrawnFullClientRpc(int playerIndex, int cardId, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        var card = ResolveCard(cardId);
        if (player == null || card == null) return;

        GameManager.Instance.Network_MirrorCardDrawn(player, card);

        // Esta ClientRpc solo llega al DUEÑO de la carta (es "targeted"), así que playerIndex
        // acá siempre es LocalPlayerIndex. En vez de reconstruir toda la mano al instante
        // (sin animación), se anima la carta volando hacia mi mano — misma animación que ya
        // usa el servidor para cualquier jugador, corriéndola ahora en mi propio cliente.
        GameManager.Instance.AddCardToCurrentHandUIWithAnimation(card, player); // hacia MI mano aunque no sea mi turno
    }

    /// <summary>
    /// La UI de la mano (PlayerHandUI) matchea las cartas por REFERENCIA de objeto, pero
    /// cada carta que llega por red se reconstruye como una instancia NUEVA de CardData
    /// (ResolveCard) — nunca va a matchear con lo que ya está dibujado, así que agregar o
    /// quitar cartas "una por una" con animación no funciona para la mano del jugador
    /// local. En su lugar, cuando algo le pasó a MI mano, se reconstruye completa desde
    /// los datos (ya correctos) con RebuildHandUIForPlayer — se pierde la animación
    /// individual de esa carta, pero la mano siempre queda visualmente consistente.
    /// </summary>
    private void RefreshMyHandVisual(int affectedPlayerIndex)
    {
        if (affectedPlayerIndex != LocalPlayerIndex || LocalPlayerIndex < 0) return;
        var me = GameManager.Instance.GetPlayer(LocalPlayerIndex);
        Debug.Log($"[NetworkGameBridge][DIAG] RefreshMyHandVisual: reconstruyendo mi mano (jugador {LocalPlayerIndex}), {(me != null ? me.hand.Count.ToString() : "null")} cartas en los datos.");
        if (me != null) GameManager.Instance.RebuildHandUIForPlayer(me);
    }

    [ClientRpc]
    private void HandCountChangedClientRpc(int playerIndex, int newCount)
    {
        if (IsServer) return;
        if (playerIndex == LocalPlayerIndex) // mi mano real ya se actualizó arriba; solo se comprueba que el conteo coincida
        {
            _serverHandCount = newCount;
            if (_handCheckRoutine != null) StopCoroutine(_handCheckRoutine);
            _handCheckRoutine = StartCoroutine(CheckMyHandCountSoon());
            return;
        }
        GameManager.Instance.Network_MirrorHandCountChanged(playerIndex, newCount);
    }

    private int _serverHandCount = -1;
    private Coroutine _handCheckRoutine;

    /// <summary>Si un rato después mi mano no tiene las mismas cartas que dice el servidor (carta fantasma o perdida), se pide la real.</summary>
    private System.Collections.IEnumerator CheckMyHandCountSoon()
    {
        yield return new WaitForSecondsRealtime(1.5f);
        _handCheckRoutine = null;
        var me = GameManager.Instance != null ? GameManager.Instance.GetPlayer(LocalPlayerIndex) : null;
        if (me == null || _serverHandCount < 0 || me.hand.Count == _serverHandCount) yield break;
        Debug.LogWarning($"[NetworkGameBridge] Mi mano tiene {me.hand.Count} cartas y el servidor dice {_serverHandCount}: se pide la mano real.");
        RequestMyCardsResync();
    }

    [ClientRpc]
    private void CardPlayedAtIndexClientRpc(int playerIndex, int handIndex, int cardId)
    {
        if (IsServer) return;
        var player = GameManager.Instance.GetPlayer(playerIndex);
        if (player == null || handIndex < 0 || handIndex >= player.hand.Count)
        {
            Debug.LogWarning($"[NetworkGameBridge][DIAG] CardPlayedAtIndexClientRpc: no se pudo aplicar (player={(player == null ? "null" : player.playerName)}, handIndex={handIndex}, handCount={(player == null ? -1 : player.hand.Count)}).");
            return;
        }
        Debug.Log($"[NetworkGameBridge][DIAG] CardPlayedAtIndexClientRpc recibido: jugador {playerIndex}, handIndex={handIndex}, cardId={cardId}. Mi LocalPlayerIndex={LocalPlayerIndex}.");
        // Usar la instancia REAL que ya está en player.hand[handIndex] (la misma que
        // PlayerHandUI usó para construir el CardUI mostrado) en vez de ResolveCard(cardId),
        // que siempre arma una instancia NUEVA. PlayerHandUI.TryRemoveCardFromHandUI (suscrito
        // a OnCardPlayed) busca el CardUI a animar por IGUALDAD DE REFERENCIA — con una
        // instancia distinta nunca encontraba nada, la animación de vuelo al descarte nunca
        // corría para el propio dueño remoto, y el RefreshMyHandVisual() de abajo reconstruía
        // la mano entera sin animación (por eso la carta "desaparecía y aparecía" en el
        // descarte sin vuelo visible para el guest).
        var actualCard = player.hand[handIndex];
        player.hand.RemoveAt(handIndex);
        GameManager.Instance.Network_MirrorCardPlayed(player, actualCard);
        // NO llamar RefreshMyHandVisual acá: TryRemoveCardFromHandUI ya se encarga de sacar y
        // reacomodar el abanico al terminar su animación (igual que la jugada local del host).
        // El aviso grande para los demás jugadores se maneja de forma unificada desde
        // Server_OnCardPlayedGeneric (ver CardUsedAnnounceClientRpc), no acá.
    }

    // ============================================================
    // Aviso de "carta usada" para los demás jugadores
    // ============================================================

    private const float AnnounceDurationSeconds = 3f;
    private Coroutine _announceHideRoutine;

    /// <summary>
    /// Reutiliza la preview de carta real del juego (misma que se usa para ver una carta en
    /// la pila de descarte) en vez de un cuadro propio, para que a los demás jugadores les
    /// aparezca con el mismo arte/tamaño que ya conocen, y se cierra sola a los pocos
    /// segundos.
    /// </summary>
    // ============================================================
    // Aviso "qué está usando" MIENTRAS el jugador activo elige el objetivo de una carta/objeto/
    // habilidad: los demás ven la carta en la preview desde que empieza a elegir (antes solo
    // aparecía después de resolver el efecto, sin contexto). Al resolver, el aviso normal
    // (ShowCardUsedAnnounce) NO vuelve a abrir la preview si ya está mostrando esa misma carta —
    // solo conserva el vuelo y reinicia el cierre automático.
    // ============================================================
    // ============================================================
    // CADENA DE EFECTOS (ver ChainManager). El servidor la dirige; estos RPCs reflejan su estado
    // en los clientes (copia ligera en GameManager.Chain). Jugar un Loot / activar una habilidad
    // en respuesta reutiliza RequestPlayCardServerRpc / RequestUseAbilityServerRpc (que validan
    // contra la ventana abierta); "Pasar" tiene su propio RPC.
    // ============================================================

    private void Server_OnChainLinkAdded(ChainLink l, int position)
    {
        ChainLinkAddedClientRpc(l.id, (int)l.kind, l.OwnerIndex, l.CardId, l.abilityIndex, l.sides, l.rollValue, l.label ?? "", position, l.SourceCardId, l.rollCategory);
    }
    private void Server_OnChainWindowOpened(float s) => ChainWindowClientRpc(true, s);
    private void Server_OnChainWindowRestarted(float s) => ChainWindowClientRpc(true, s);
    private void Server_OnChainWindowClosed() => ChainWindowClientRpc(false, 0f);
    private void Server_OnChainLinkResolving(ChainLink l) => ChainLinkResolvingClientRpc(l.id);
    private void Server_OnChainLinkCancelled(ChainLink l) => ChainLinkCancelledClientRpc(l.id);
    private void Server_OnChainLinkResolved(ChainLink l, ChainLinkState s) => ChainLinkResolvedClientRpc(l.id, (int)s);
    private void Server_OnChainClosed() => ChainClosedClientRpc();
    private void Server_OnChainRollChanged(int id, int value, bool reroll) => ChainRollChangedClientRpc(id, value, reroll);

    private void Server_OnCoinLossAnimation(PlayerData p, int amount)
    {
        if (p == null) return;
        CoinLossAnimationClientRpc(PlayerIndex(p), amount);
    }

    [ClientRpc]
    private void CoinLossAnimationClientRpc(int playerIndex, int amount)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorCoinLossAnimation(gm.GetPlayer(playerIndex), amount);
    }

    private void Server_OnCreditCardChanged(bool on) { CreditCardClientRpc(on); }

    [ClientRpc]
    private void CreditCardClientRpc(bool on)
    {
        if (IsServer) return;
        GameManager.Instance?.Network_MirrorCreditCard(on);
    }

    private void Server_OnPlayerLootStateChanged(PlayerData p)
    {
        if (p == null) return;
        PlayerLootStateClientRpc(PlayerIndex(p), p.lootPlaysRemaining, p.characterAbilityReady, (Mathf.Clamp(p.tempRollBonus, -400, 400) + 500) + (Mathf.Clamp(p.nextAttackRollMod, -400, 400) + 500) * 1000, p.tempAttackBonus, p.damagePrevention, p.damageInstanceCap, p.tempHealthBonus, (p.extraTurns & 0xFFFFF) | (p.jailShield ? 1 << 20 : 0) | (Mathf.Clamp(p.telepathyNumber, 0, 7) << 21) | (Mathf.Clamp(p.redCandleNumber, 0, 7) << 24) | (p.siblingMarked ? 1 << 27 : 0) | (p.siblingAttacking ? 1 << 28 : 0), (p.unlimitedLootPlays ? 1 : 0) | (p.blankCardPending ? 2 : 0) | (p.compostPending > 0 ? 4 : 0) | (Mathf.Clamp(p.crystalBallNumber, 0, 7) << 4) | (p.damageReduceTo1 ? 128 : 0) | (Mathf.Clamp(p.doubleLootStacks, 0, 3) << 8) | (Mathf.Clamp(p.mustAttackAny, 0, 7) << 10) | (Mathf.Clamp(p.mustAttackDeck, 0, 7) << 13) | (Mathf.Clamp(p.skipTurns, 0, 3) << 16) | (Mathf.Clamp(p.extraAttacksBadge, 0, 15) << 18) | (p.holyCardShield ? 1 << 22 : 0) | ((Mathf.Clamp(p.attackedMonsterDiceMod, -7, 7) + 8) << 23) | (Mathf.Clamp(p.bonusLootPlays, 0, 7) << 27) | (p.lemonMishapActive ? 1 << 30 : 0) | (p.mutantSpiderPending > 0 ? 1 << 31 : 0));
    }

    /// <summary>Estado de un objeto tras RESOLVER su eslabón (contadores, alma, tapeo) — sin repetir el aviso de "carta usada".</summary>
    private void Server_OnItemStateChanged(PlayerData player, CardData item)
    {
        int idx = PlayerIndex(player);
        if (idx < 0 || item == null) return;
        ItemActivatedClientRpc(idx, item.cardId, item.counters, item.isReady, item.cardType == CardType.Soul);
    }

    [ClientRpc]
    private void ChainLinkAddedClientRpc(int id, int kind, int ownerIdx, int cardId, int abilityIdx, int sides, int rollValue, string label, int position, int sourceCardId, int rollCategory)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        var linkOwner = gm.GetPlayer(ownerIdx);
        // Diplopia convertida en copia: el eslabón usa la carta del tablero del dueño (se ve la carta copiada, igual que en el servidor)
        CardData linkCard = null;
        if (cardId >= 0 && linkOwner != null)
            linkCard = linkOwner.passiveItems.Find(c => c != null && c.cardId == cardId && c.copyOriginal != null)
                ?? linkOwner.activeItems.Find(c => c != null && c.cardId == cardId && c.copyOriginal != null); // también Modeling Clay
        if (linkCard != null && linkCard.IsGlitchCopy && label != null && label.StartsWith("Glitch:")) linkCard = linkCard.copyOriginal; // el efecto de Glitch muestra a Glitch
        var link = new ChainLink
        {
            id = id, kind = (ChainLinkKind)kind, owner = linkOwner,
            card = cardId == GameManager.CharacterCardId ? gm.CharacterCardFor(linkOwner) : linkCard ?? (cardId >= 0 ? ResolveCard(cardId) : null),
            abilityIndex = abilityIdx, sides = sides, rollValue = rollValue, label = label, rollCategory = rollCategory,
            sourceCard = sourceCardId >= 0 ? ResolveCard(sourceCardId) : null
        };
        gm.Network_MirrorChainLinkAdded(link, position);
    }

    [ClientRpc]
    private void ChainWindowClientRpc(bool open, float seconds)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorChainWindow(open, seconds);
    }

    [ClientRpc]
    private void ChainLinkResolvingClientRpc(int id)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorChainLinkResolving(id);
    }

    [ClientRpc]
    private void ChainLinkCancelledClientRpc(int id)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorChainLinkCancelled(id);
    }

    [ClientRpc]
    private void ChainLinkResolvedClientRpc(int id, int state)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorChainLinkResolved(id, (ChainLinkState)state);
    }

    [ClientRpc]
    private void ChainClosedClientRpc()
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorChainClosed();
    }

    [ClientRpc]
    private void ChainRollChangedClientRpc(int id, int value, bool reroll)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorChainRollChanged(id, value, reroll);
    }

    [ClientRpc]
    private void PlayerLootStateClientRpc(int playerIndex, int plays, bool abilityReady, int rollBonus, int attackBuff, int damagePrevent, int instanceCap, int tempHealth, int extraTurns, int flags)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorLootState(gm.GetPlayer(playerIndex), plays, abilityReady, rollBonus, attackBuff, damagePrevent, instanceCap, tempHealth, extraTurns, flags);
    }

    private void Server_OnItemCountersChanged(PlayerData owner, CardData item)
    {
        if (!IsServer || owner == null || item == null) return;
        ItemCountersClientRpc(PlayerIndex(owner), item.cardId, item.counters);
    }

    private void Server_OnCoinsToItem(PlayerData owner, CardData item, int amount)
    {
        if (!IsServer || owner == null || item == null) return;
        CoinsToItemClientRpc(PlayerIndex(owner), item.cardId, amount);
    }

    private void Server_OnItemCopyChanged(PlayerData owner, CardData item, CardData src)
    {
        if (!IsServer || owner == null || item == null) return;
        ItemCopyClientRpc(PlayerIndex(owner), item.cardId, src != null ? src.cardId : -1, item.IsClayCopy ? 1 : item.copyOneShot ? 2 : item.IsGlitch ? 3 : 0);
    }

    // Monster Manual: monstruo que el jugador activo debe atacar (-1: ninguno)
    private void Server_OnForcedAttackChanged(CardData monster)
    {
        if (!IsServer) return;
        ForcedAttackClientRpc(monster != null ? GameManager.Instance.ForcedAttackSlotIndex(monster) : -1);
    }

    [ClientRpc]
    private void ForcedAttackClientRpc(int slotIndex)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorForcedAttack(slotIndex);
    }

    // Mom's Shovel: a un jugador le robaron un alma (no va al descarte)
    private void Server_OnVoteBadges(int[] codes, int[] counts) { if (IsServer) VoteBadgesClientRpc(codes, counts); }

    [ClientRpc]
    private void VoteBadgesClientRpc(int[] codes, int[] counts)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorVoteBadges(codes, counts);
    }

    private void Server_OnDeckTopToBottom(int deck) { if (IsServer) DeckTopToBottomClientRpc(deck); }

    private void Server_OnPurchasesChanged(int n) { if (IsServer) PurchasesClientRpc(n); }

    [ClientRpc]
    private void PurchasesClientRpc(int n)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorPurchases(n);
    }

    /// <summary>The Capricious: un cliente usa su habilidad para poner un objeto de la tienda en el descarte.</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RequestCapriciousDiscardServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var p)) return;
        GameManager.Instance?.UseCapriciousDiscard(p);
    }

    /// <summary>Guppy's Eye: un cliente pulsó el ojo sobre el personaje de otro jugador; solo él recibe esa mano (no se avisa a nadie).</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RequestGuppysEyeServerRpc(int targetIndex, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var viewer)) return;
        var gm = GameManager.Instance;
        var target = gm.GetPlayer(targetIndex);
        var hand = gm.GuppysEyeHand(viewer, target);
        if (hand == null) return;
        var ids = new int[hand.Count];
        for (int i = 0; i < hand.Count; i++) ids[i] = hand[i] != null ? hand[i].cardId : -1;
        GuppysEyeHandClientRpc(targetIndex, ids, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { rpcParams.Receive.SenderClientId } } });
    }

    [ClientRpc]
    private void GuppysEyeHandClientRpc(int targetIndex, int[] ids, ClientRpcParams p = default)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        var cards = new System.Collections.Generic.List<CardData>();
        foreach (var id in ids) { var c = id >= 0 ? ResolveCard(id) : null; if (c != null) cards.Add(c); }
        gm.ShowGuppysEyeHandLocal(gm.GetPlayer(targetIndex), cards);
    }

    /// <summary>There's Options: un cliente pulsó el ojo del mazo de Tesoros.</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RequestTreasurePeekServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        GameManager.Instance.BeginTreasurePeek(player);
    }

    [ClientRpc]
    private void DeckTopToBottomClientRpc(int deck)
    {
        if (IsServer) return;
        GameManager.Instance.Network_MirrorDeckTopToBottom(deck);
    }

    private void Server_OnVoteProgress(int voted, int total) { if (IsServer) VoteProgressClientRpc(voted, total); }

    [ClientRpc]
    private void VoteProgressClientRpc(int voted, int total)
    {
        if (IsServer) return;
        GameManager.Instance.ShowVoteProgressLocal(voted, total);
    }

    private void Server_OnDetonatorVote(int[] codes) { if (IsServer) DetonatorVoteClientRpc(codes != null, codes ?? new int[0]); }

    /// <summary>Remote Detonator: abre (o cierra) la votación simultánea en cada cliente.</summary>
    [ClientRpc]
    private void DetonatorVoteClientRpc(bool open, int[] codes)
    {
        if (IsServer) return;
        GameManager.Instance.BeginDetonatorVoteLocal(open ? codes : null);
    }

    [ServerRpc(RequireOwnership = false)]
    public void DetonatorVoteServerRpc(int code, ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        GameManager.Instance.SubmitDetonatorVote(player, code);
    }

    private void Server_OnSoulStolen(PlayerData victim, CardData soul)
    {
        if (!IsServer || victim == null) return;
        SoulStolenClientRpc(PlayerIndex(victim), soul != null ? soul.cardId : -1);
    }

    [ClientRpc]
    private void SoulStolenClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p == null) return;
        CardData c = null;
        if (cardId >= 0) c = p.soulCards.Find(x => x != null && x.cardId == cardId) ?? ResolveCard(cardId);
        GameManager.Instance.Network_MirrorSoulStolen(p, c);
    }

    /// <summary>Aviso corto solo en la pantalla de un cliente (p.ej. por qué no puede pasar el turno).</summary>
    [ClientRpc]
    private void LocalHintClientRpc(string message, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        GameManager.Instance.DenyHint(message); // es un "no puedes hacer eso" para este jugador: suena el buzz
    }

    /// <summary>Diplopia: el objeto pasa a ser copia de srcCardId (o deja de serlo con -1).</summary>
    [ClientRpc]
    private void ItemCopyClientRpc(int playerIndex, int itemCardId, int srcCardId, int copyMode)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorItemCopy(gm.GetPlayer(playerIndex), itemCardId, srcCardId >= 0 ? ResolveCard(srcCardId) : null, copyMode);
    }

    [ClientRpc]
    private void CoinsToItemClientRpc(int playerIndex, int cardId, int amount)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        var p = gm.GetPlayer(playerIndex);
        if (p == null) return;
        var item = p.activeItems.Find(c => c != null && c.cardId == cardId) ?? p.passiveItems.Find(c => c != null && c.cardId == cardId);
        if (item != null) gm.PlayCoinsToItemVisual(p, item, amount);
    }

    [ClientRpc]
    private void ItemCountersClientRpc(int playerIndex, int cardId, int counters)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorItemCounters(gm.GetPlayer(playerIndex), cardId, counters);
    }

    /// <summary>Un cliente renuncia a responder en la ventana actual.</summary>
    [ServerRpc(RequireOwnership = false)]
    public void PassChainServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!TryGetSenderPlayer(rpcParams, out var player)) return;
        GameManager.Instance.Chain.Pass(player);
    }

    private int _announceKeyPlayer = -1;
    private int _announceKeyCard = -1;
    private const float TargetingAnnounceHoldSeconds = 40f; // respaldo si nadie cierra el aviso

    private void Server_OnTargetingStarted(PlayerData player, CardData card) => BeginTargetingAnnounce(PlayerIndex(player), card);

    /// <summary>El host (único con TargetingManager activo en el servidor) canceló su propia selección.</summary>
    private void Server_OnHostTargetingCanceled()
    {
        if (this == null || !IsSpawned || !IsServer) return; // puente de una partida anterior (ya destruido)
        EndTargetingAnnounce();
    }

    private void BeginTargetingAnnounce(int idx, CardData card)
    {
        if (!IsServer || idx < 0 || card == null) return;
        TargetingAnnounceClientRpc(idx, card.cardId);
        if (idx != LocalPlayerIndex) ShowTargetingAnnounce(idx, card);
    }

    private bool _targetNoticeShown;

    /// <summary>
    /// Otro jugador está eligiendo el objetivo de una carta: solo un aviso de texto. La carta NO se muestra todavía
    /// (aún no entró en la cadena; se ve cuando se juega de verdad, con el aviso normal de carta usada).
    /// </summary>
    private void ShowTargetingAnnounce(int idx, CardData card)
    {
        var gm = GameManager.Instance;
        var p = gm != null ? gm.GetPlayer(idx) : null;
        if (p == null) return;
        _targetNoticeShown = true;
        gm.ShowWaitNotice($"{p.playerName} está eligiendo un objetivo...");
    }

    [ClientRpc]
    private void TargetingAnnounceClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        if (playerIndex == LocalPlayerIndex) return; // quien elige el objetivo ya ve su propia carta
        var card = ResolveCard(cardId);
        if (card != null) ShowTargetingAnnounce(playerIndex, card);
    }

    /// <summary>Cierra el aviso de targeting en todos (cancelación o timeout).</summary>
    private void EndTargetingAnnounce()
    {
        if (!IsServer) return;
        TargetingAnnounceEndClientRpc();
        ClearTargetingAnnounceLocal();
    }

    [ClientRpc]
    private void TargetingAnnounceEndClientRpc()
    {
        if (IsServer) return;
        ClearTargetingAnnounceLocal();
    }

    private void ClearTargetingAnnounceLocal()
    {
        if (_targetNoticeShown) { _targetNoticeShown = false; GameManager.Instance?.HideWaitNotice(); }
        if (_announceKeyPlayer < 0) return;
        _announceKeyPlayer = -1;
        _announceKeyCard = -1;
        if (_announceHideRoutine != null) { StopCoroutine(_announceHideRoutine); _announceHideRoutine = null; }
        CardPreviewUI.Instance?.HidePreview();
    }

    /// <summary>Engancha la cancelación local (ESC/click derecho) del targeting remoto; devuelve cómo desengancharla.</summary>
    // ---------------------------------------------------------------- Objetivo genérico (Placebo...)

    private System.Action<TargetSelection> _remoteTargetCb;
    private ulong _remoteTargetClient;

    /// <summary>Servidor: pide al cliente de 'player' que elija un objetivo. false si ese jugador no es un cliente remoto.</summary>
    public bool RequestRemoteTarget(PlayerData player, CardData source, HashSet<TargetType> allowed, System.Action<TargetSelection> onChosen)
    {
        if (!IsServer || player == null || source == null) return false;
        var cid = GetClientIdForPlayerIndex(PlayerIndex(player));
        if (!cid.HasValue || cid.Value == NetworkManager.Singleton.LocalClientId) return false;
        if (_remoteTargetCb != null) { var old = _remoteTargetCb; _remoteTargetCb = null; old(null); }
        _remoteTargetCb = onChosen;
        _remoteTargetClient = cid.Value;
        var ids = new List<int>(); foreach (var t in allowed) ids.Add((int)t);
        RemoteTargetClientRpc(source.cardId, ids.ToArray(), new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { cid.Value } } });
        BeginTargetingAnnounce(PlayerIndex(player), source);
        return true;
    }

    [ClientRpc]
    private void RemoteTargetClientRpc(int cardId, int[] allowedTargetTypes, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        var card = ResolveCard(cardId);
        var allowed = new HashSet<TargetType>();
        foreach (var t in allowedTargetTypes) allowed.Add((TargetType)t);
        GameManager.Instance.BeginTargetLocal(card, allowed, sel =>
        {
            if (sel == null) { RemoteTargetServerRpc(-1, -1, -1, -1); return; }
            int pIdx = sel.targetPlayer != null ? sel.targetPlayer.playerId : -1;
            int slotIdx = -1;
            if (sel.targetType == TargetType.Monster && sel.targetMonsterCard != null && MonsterSlotManager.Instance != null)
                slotIdx = MonsterSlotManager.Instance.GetAllSlots().FindIndex(s => s.CurrentMonster == sel.targetMonsterCard);
            RemoteTargetServerRpc((int)sel.targetType, pIdx, slotIdx, sel.targetType == TargetType.Deck ? (int)sel.targetDeck : sel.targetLinkId);
        });
    }

    [ServerRpc(RequireOwnership = false)]
    private void RemoteTargetServerRpc(int targetTypeInt, int targetPlayerIndex, int targetMonsterSlotIndex, int targetLinkId, ServerRpcParams rpcParams = default)
    {
        if (_remoteTargetCb == null || rpcParams.Receive.SenderClientId != _remoteTargetClient) return;
        var cb = _remoteTargetCb;
        _remoteTargetCb = null;
        EndTargetingAnnounce();
        if (targetTypeInt < 0) { cb(null); return; }
        var selection = new TargetSelection { targetType = (TargetType)targetTypeInt };
        switch (selection.targetType)
        {
            case TargetType.Deck: selection.targetDeck = (DeckType)targetLinkId; break;
            case TargetType.ChainLink: selection.targetLinkId = targetLinkId; break;
            case TargetType.Player: selection.targetPlayer = targetPlayerIndex >= 0 ? GameManager.Instance.GetPlayer(targetPlayerIndex) : null; break;
            case TargetType.Monster:
                var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                if (slots != null && targetMonsterSlotIndex >= 0 && targetMonsterSlotIndex < slots.Count) selection.targetMonsterCard = slots[targetMonsterSlotIndex].CurrentMonster;
                break;
        }
        cb(selection);
    }

    private System.Action HookRemoteTargetingCancel()
    {
        System.Action h = null;
        h = () =>
        {
            TargetingManager.OnTargetingUserCanceled -= h;
            if (this == null || !IsSpawned) return;
            NotifyTargetingCanceledServerRpc();
        };
        TargetingManager.OnTargetingUserCanceled += h;
        return () => TargetingManager.OnTargetingUserCanceled -= h;
    }

    [ServerRpc(RequireOwnership = false)]
    private void NotifyTargetingCanceledServerRpc(ServerRpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        // Liberar la selección pendiente de ese cliente (antes esperaba el timeout de 30s,
        // bloqueando otras jugadas con objetivo) y cerrar el aviso a los demás.
        if (_pendingTargetPlay != null && _pendingTargetPlay.senderClientId == sender) _pendingTargetPlay = null;
        if (_pendingItemActivation != null && _pendingItemActivation.senderClientId == sender) _pendingItemActivation = null;
        if (_pendingAbilityActivation != null && _pendingAbilityActivation.senderClientId == sender) _pendingAbilityActivation = null;
        EndTargetingAnnounce();
    }

    private void ShowCardUsedAnnounce(int playerIndex, CardData card, bool flyToDiscard = true)
    {
        if (card == null || CardPreviewUI.Instance == null) return;
        if (_targetNoticeShown) { _targetNoticeShown = false; GameManager.Instance?.HideWaitNotice(); } // ya eligió: se quita "está eligiendo un objetivo"
        // Si ya se estaba mostrando esta carta por el targeting, no reabrir la preview (los demás
        // ya la ven): solo seguir con el vuelo y reiniciar el cierre automático.
        bool alreadyShown = _announceKeyPlayer == playerIndex && _announceKeyCard == card.cardId;
        _announceKeyPlayer = -1;
        _announceKeyCard = -1;
        if (alreadyShown)
        {
            if (flyToDiscard)
            {
                var ap = GameManager.Instance?.GetPlayer(playerIndex);
                var sp = GameManager.Instance?.TryGetPlayerHandWorldPosition(ap);
                if (sp.HasValue) GameManager.Instance.AnimateItemToDiscard(card, ap, sp.Value, 0.2f);
            }
            if (_announceHideRoutine != null) StopCoroutine(_announceHideRoutine);
            _announceHideRoutine = StartCoroutine(HideAnnounceAfterDelay(AnnounceDurationSeconds));
            return;
        }
        Debug.Log($"[NetworkGameBridge][DIAG] ShowCardUsedAnnounce: playerIndex={playerIndex}, carta='{card.cardName}', IsServer={IsServer}, LocalPlayerIndex={LocalPlayerIndex}, hideRoutineActivaAntes={(_announceHideRoutine != null)}");
        if (!CardPreviewUI.LocalPanelOpen) CardPreviewUI.Instance.ShowCardData(card, grayscale: false); // con un panel de decisión abierto, solo el vuelo

        // Animar la carta volando desde la mano del jugador que la usó hasta la pila de
        // descarte, en simultáneo con el aviso. Se reutiliza AnimateItemToDiscard (ya existe
        // y funciona) pasándole explícitamente el origen como posición world-space. OJO:
        // handFanContainer.position NO sirve como world pos directa (vive en un Canvas, esa
        // posición no es interpretable por Camera.main.ScreenToWorldPoint), por eso antes el
        // vuelo terminaba en un punto sin relación (ej. cerca de la tienda) para cualquier
        // jugador que no fuera el local. TryGetPlayerHandWorldPosition hace la conversión
        // pantalla->mundo correcta (mismo criterio que usa el destino del descarte).
        var animPlayer = GameManager.Instance?.GetPlayer(playerIndex);
        var startPos = GameManager.Instance?.TryGetPlayerHandWorldPosition(animPlayer);
        if (flyToDiscard && startPos.HasValue)
        {
            GameManager.Instance.AnimateItemToDiscard(card, animPlayer, startPos.Value, 0.2f);
        }

        if (_announceHideRoutine != null) StopCoroutine(_announceHideRoutine);
        _announceHideRoutine = StartCoroutine(HideAnnounceAfterDelay());
        Debug.Log($"[NetworkGameBridge][DIAG] ShowCardUsedAnnounce: coroutine de auto-ocultado (re)iniciada.");
    }

    private System.Collections.IEnumerator HideAnnounceAfterDelay(float seconds = -1f)
    {
        if (seconds < 0f) seconds = AnnounceDurationSeconds;
        yield return new WaitForSecondsRealtime(seconds);
        _announceKeyPlayer = -1;
        _announceKeyCard = -1;
        Debug.Log($"[NetworkGameBridge][DIAG] HideAnnounceAfterDelay: {AnnounceDurationSeconds}s cumplidos, llamando HidePreview(). CardPreviewUI.Instance={(CardPreviewUI.Instance == null ? "NULL" : "ok")}");
        CardPreviewUI.Instance?.HidePreview();
        _announceHideRoutine = null;
    }

    [ClientRpc]
    private void CardUsedAnnounceClientRpc(int playerIndex, int cardId)
    {
        Debug.Log($"[NetworkGameBridge][DIAG] CardUsedAnnounceClientRpc recibido: playerIndex={playerIndex}, cardId={cardId}, IsServer={IsServer}, LocalPlayerIndex={LocalPlayerIndex}");
        if (IsServer) return; // el host ya lo maneja directo desde Server_OnCardPlayedGeneric
        if (playerIndex == LocalPlayerIndex) return; // no mostrármela a mí mismo
        var card = ResolveCard(cardId);
        if (card != null) ShowCardUsedAnnounce(playerIndex, card, flyToDiscard: card.isSingleUse);
    }

    private static GUIStyle _centerMessageStyle;

    /// <summary>
    /// Dibuja un mensaje grande centrado en pantalla, con fondo semitransparente para que
    /// se lea bien encima del tablero. Estático y público para que NetworkBootstrap
    /// (que muestra "esperando jugadores X/Y" antes de que este componente exista) pueda
    /// usar exactamente el mismo estilo.
    /// </summary>
    public static void DrawCenterMessage(string message)
    {
        // IMGUI se dibuja encima de toda la interfaz: con el menú de pausa (o su aviso) abierto, el mensaje no se muestra
        if (PauseMenuUI.IsOpen || PauseMenuUI.NoticeOpen) return;
        if (_centerMessageStyle == null)
        {
            // Fuente del juego (boi). IMGUI usa Font legacy, no TMP_FontAsset.
            var gameFont = Resources.Load<Font>("Fonts/boi");
            if (gameFont == null)
            {
                // Respaldo: el archivo fuente del TMP Font Asset por defecto (que es boi).
                var tmpDefault = TMPro.TMP_Settings.defaultFontAsset;
                if (tmpDefault != null) gameFont = tmpDefault.sourceFontFile;
            }
            Debug.Log($"[NetworkGameBridge][DIAG] DrawCenterMessage: fuente IMGUI = {(gameFont != null ? gameFont.name : "NULL (usa la de Unity)")}");
            _centerMessageStyle = new GUIStyle
            {
                font = gameFont,
                fontSize = 36,
                alignment = TextAnchor.MiddleCenter,
                fontStyle = gameFont != null ? FontStyle.Normal : FontStyle.Bold,
                normal = { textColor = Color.white }
            };
        }

        var rect = new Rect(0, Screen.height / 2f - 60f, Screen.width, 120f);
        var prevColor = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = prevColor;

        // Borde negro: IMGUI no tiene contorno, así que se dibuja el texto en negro
        // desplazado en 8 direcciones y encima el blanco.
        var prevStyleColor = _centerMessageStyle.normal.textColor;
        _centerMessageStyle.normal.textColor = Color.black;
        for (int dx = -2; dx <= 2; dx += 2)
        {
            for (int dy = -2; dy <= 2; dy += 2)
            {
                if (dx == 0 && dy == 0) continue;
                GUI.Label(new Rect(rect.x + dx, rect.y + dy, rect.width, rect.height), message, _centerMessageStyle);
            }
        }
        _centerMessageStyle.normal.textColor = prevStyleColor;
        GUI.Label(rect, message, _centerMessageStyle);
    }

    private void OnGUI()
    {
        // Overlay propio (no depende de CharacterSelectionUI) para el mensaje de "esperando
        // a que los demás elijan personaje" — así se ve seguro, pase lo que pase con el
        // panel de selección original.
        if (DrawSaveMessages()) return;
        if (_awaitingOtherPlayersCharacterChoice)
        {
            DrawCenterMessage("Esperando a que los demás jugadores elijan su personaje...");
        }
    }

    [ClientRpc]
    private void CardDiscardedClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        var player = playerIndex >= 0 ? GameManager.Instance.GetPlayer(playerIndex) : null;
        var card = ResolveCard(cardId);
        Debug.Log($"[NetworkGameBridge][DIAG] CardDiscardedClientRpc recibido: jugador={playerIndex}, cardId={cardId}, resuelto={(card == null ? "NULL" : card.cardName)}");
        if (card != null) GameManager.Instance.Network_MirrorCardDiscarded(player, card);
    }

    [ClientRpc]
    private void HealthChangedClientRpc(int playerIndex, int newHealth)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p != null) GameManager.Instance.Network_MirrorHealthChanged(p, newHealth);
    }

    private void Server_OnCoinTransfer(PlayerData from, PlayerData to) => CoinTransferClientRpc(PlayerIndex(from), PlayerIndex(to));

    [ClientRpc]
    private void CoinTransferClientRpc(int fromIdx, int toIdx)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorCoinTransfer(gm.GetPlayer(fromIdx), gm.GetPlayer(toIdx));
    }

    [ClientRpc]
    private void CoinsChangedClientRpc(int playerIndex, int newCoins)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p != null) GameManager.Instance.Network_MirrorCoinsChanged(p, newCoins);
    }

    [ClientRpc]
    private void PlayerAttackChangedClientRpc(int playerIndex, int newAttack)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p != null) GameManager.Instance.Network_MirrorPlayerAttackChanged(p, newAttack);
    }

    [ClientRpc]
    private void MonsterAttackChangedClientRpc(int slotIndex, int newAttack)
    {
        if (IsServer) return;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null || slotIndex < 0 || slotIndex >= slots.Count) return;
        var slot = slots[slotIndex];
        if (slot != null && slot.HasMonster())
        {
            GameManager.Instance.Network_MirrorMonsterAttackChanged(slot.GetMonsterData(), newAttack);
        }
    }

    [ClientRpc]
    private void SoulCollectedClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        var c = ResolveCard(cardId);
        if (p != null) GameManager.Instance.Network_MirrorSoulCollected(p, c);
    }

    /// <summary>Judgement: el jugador perdió un alma (cardId de la carta del alma, o -1).</summary>
    [ClientRpc]
    private void SoulLostClientRpc(int playerIndex, int cardId)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p == null) return;
        CardData c = null;
        if (cardId >= 0) c = p.soulCards.Find(x => x != null && x.cardId == cardId) ?? ResolveCard(cardId);
        GameManager.Instance.Network_MirrorSoulLost(p, c);
    }

    [ClientRpc]
    private void PlayerDamagedClientRpc(int playerIndex)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p != null) GameManager.Instance.Network_MirrorPlayerDamaged(p);
    }

    [ClientRpc]
    private void PlayerDiedClientRpc(int playerIndex)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p != null) GameManager.Instance.Network_MirrorPlayerDied(p);
    }

    [ClientRpc]
    private void PlayerWonClientRpc(int playerIndex)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        if (p != null) GameManager.Instance.Network_MirrorPlayerWon(p);
    }

    [ClientRpc]
    private void ShopUpdatedClientRpc(int[] cardIds)
    {
        if (IsServer) return;
        var shop = cardIds.Select(ResolveCard).ToList();
        GameManager.Instance.Network_MirrorShopUpdated(shop);
    }

    [ClientRpc]
    private void TreasurePurchasedClientRpc(int playerIndex, int cardId, int slot)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        var c = ResolveCard(cardId);
        if (p != null) GameManager.Instance.Network_MirrorTreasurePurchased(p, c, slot);
        // Antes esto se saltaba para el propio comprador (playerIndex == LocalPlayerIndex),
        // asumiendo que un cliente remoto nunca tenía animación de compra propia — pero
        // Network_MirrorTreasurePurchased ahora SIEMPRE suprime el refresh de items de este
        // jugador antes de llegar acá, y esta es la única llamada que lo libera. Si se sigue
        // saltando para el comprador remoto, su tablero queda con los items congelados para
        // siempre después de comprar. Ahora corre para todos por igual.
        if (p != null && c != null)
        {
            GameManager.Instance.AnimateTreasurePurchaseObserved(c, p, slot);
        }
    }

    [ClientRpc]
    private void CombatStartedClientRpc(int playerIndex, int slotIndex)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        MonsterSlot slot = (slots != null && slotIndex >= 0 && slotIndex < slots.Count) ? slots[slotIndex] : null;
        if (p != null) GameManager.Instance.Network_MirrorCombatStarted(p, slot);
    }

    [ClientRpc]
    private void CombatEndedClientRpc(int playerIndex, int slotIndex)
    {
        if (IsServer) return;
        var p = GameManager.Instance.GetPlayer(playerIndex);
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        MonsterSlot slot = (slots != null && slotIndex >= 0 && slotIndex < slots.Count) ? slots[slotIndex] : null;
        if (p != null) GameManager.Instance.Network_MirrorCombatEnded(p, slot);
    }

    /// <summary>
    /// Replica en los demás clientes el vuelo del monstruo derrotado hacia el mazo de
    /// descarte de Monstruos (el servidor/host ya lo vio localmente vía GameManager.DiscardMonster).
    /// </summary>
    private void Server_OnMonsterDiscardFlight(CardData card, Vector3 startPos)
    {
        if (!IsServer || card == null) return;
        MonsterDiscardFlightPosClientRpc(card.cardId, startPos);
    }

    [ClientRpc]
    private void MonsterDiscardFlightPosClientRpc(int cardId, Vector3 startPos)
    {
        if (IsServer) return;
        var card = ResolveCard(cardId);
        if (card != null) GameManager.Instance.PlayMonsterDiscardFlight(card, startPos);
    }

    [ClientRpc]
    private void MonsterDiscardedFlightClientRpc(int slotIndex, int cardId)
    {
        if (IsServer) return;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null || slotIndex < 0 || slotIndex >= slots.Count) return;
        var slot = slots[slotIndex];
        var card = ResolveCard(cardId);
        if (slot == null || card == null) return;
        GameManager.Instance.PlayMonsterDiscardFlight(card, slot.transform.position);
    }

    /// <summary>
    /// Servidor: manda la PILA completa de cada espacio (base + monstruos colocados encima desde el mazo), no solo la carta de arriba.
    /// counts[i] = cartas del espacio i; ids = por espacio, primero la base (-1 si no hay) y luego las de encima en orden.
    /// </summary>
    private void SendMonsterSlotStacks(List<MonsterSlot> slots)
    {
        if (!IsServer || slots == null) return;
        var counts = new List<int>();
        var ids = new List<int>();
        foreach (var sl in slots)
        {
            if (sl != null && sl.IsSpecialSlot) continue; // Gus: cada proceso lo arma con el cambio de habitación (siempre va al final)
            if (sl == null) { counts.Add(1); ids.Add(-1); continue; }
            var baseCard = sl.GetBaseMonster();
            var over = sl.GetOverlayMonsters();
            counts.Add(1 + over.Count);
            ids.Add(baseCard != null ? baseCard.cardId : -1);
            foreach (var o in over) ids.Add(o != null ? o.cardId : -1);
        }
        MonsterSlotStacksClientRpc(counts.ToArray(), ids.ToArray());
    }

    [ClientRpc]
    private void MonsterSlotStacksClientRpc(int[] counts, int[] ids)
    {
        if (IsServer) return;
        var mgr = MonsterSlotManager.Instance;
        var slots = mgr != null ? mgr.GetAllSlots() : null;
        if (slots == null) return;
        while (mgr.GetSlotCount() < counts.Length) // espacios normales (sin el de Gus)
        {
            if (!mgr.AddMonsterSlot(false)) break;
            slots = mgr.GetAllSlots(); // GetAllSlots devuelve una copia
        }
        int p = 0;
        for (int i = 0; i < counts.Length; i++)
        {
            int n = counts[i];
            int baseId = p < ids.Length ? ids[p] : -1;
            var over = new List<int>();
            for (int k = 1; k < n && p + k < ids.Length; k++) over.Add(ids[p + k]);
            p += n;
            if (i >= slots.Count || slots[i] == null || slots[i].IsSpecialSlot) continue;
            ApplySlotStack(mgr, slots[i], baseId, over);
        }
    }

    /// <summary>Cliente: deja el espacio con esa pila. Si solo se agregó/quitó arriba, se agrega/quita esa carta (sin reconstruir lo de abajo).</summary>
    private void ApplySlotStack(MonsterSlotManager mgr, MonsterSlot slot, int baseId, List<int> over)
    {
        var curBase = slot.GetBaseMonster();
        int curBaseId = curBase != null ? curBase.cardId : -1;
        var curOver = slot.GetOverlayMonsters();
        if (curBaseId == baseId)
        {
            int common = 0;
            while (common < curOver.Count && common < over.Count && curOver[common] != null && curOver[common].cardId == over[common]) common++;
            if (common == curOver.Count)
            {
                // Se colocaron cartas encima: se agregan las nuevas
                for (int k = common; k < over.Count; k++) AddOverlayLocal(mgr, slot, over[k]);
                return;
            }
            if (common == over.Count)
            {
                // Se quitaron las de arriba (murieron / se descartó el evento): se quitan, queda visible la de abajo
                for (int k = curOver.Count; k > common; k--) slot.RemoveTopMonsterOnly();
                return;
            }
        }
        // Cambió la base u otra cosa: se reconstruye el espacio entero
        slot.ClearMonster();
        var b = ResolveCard(baseId);
        if (b != null) mgr.SetMonsterDirect(slot, b);
        foreach (var id in over) AddOverlayLocal(mgr, slot, id);
    }

    private void AddOverlayLocal(MonsterSlotManager mgr, MonsterSlot slot, int cardId)
    {
        var c = ResolveCard(cardId);
        if (c == null) return;
        var obj = mgr.CreateMonsterCardObject(c);
        if (obj != null) slot.SetMonsterOverlay(c, obj);
    }

    [ClientRpc]
    private void MonsterSlotsSnapshotClientRpc(int[] cardIds)
    {
        if (IsServer) return;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return;
        // El servidor expandió los espacios de monstruos (XL Floor!): se crean los que falten (sin robar del mazo local)
        while (slots.Count < cardIds.Length)
        {
            if (!MonsterSlotManager.Instance.AddMonsterSlot(false)) break;
            slots = MonsterSlotManager.Instance.GetAllSlots(); // GetAllSlots devuelve una copia
        }
        for (int i = 0; i < slots.Count && i < cardIds.Length; i++)
        {
            if (slots[i] != null && slots[i].IsSpecialSlot) continue; // Gus
            var card = ResolveCard(cardIds[i]);
            if (card != null)
            {
                MonsterSlotManager.Instance.SetMonsterDirect(slots[i], card);
            }
            else if (slots[i] != null && slots[i].HasMonster())
            {
                // cardIds[i] == -1: el servidor no tiene ningún monstruo en este slot ahora
                // (p.ej. se agotó el mazo de Monstruos y no hubo con qué reponerlo tras una
                // derrota). Antes esto se ignoraba en silencio, dejando el monstruo viejo
                // visible en este cliente para siempre aunque el servidor ya lo hubiera vaciado
                // — esto es lo que causaba que un mismo slot mostrara un monstruo distinto (o
                // vacío) en cada pantalla después de matar uno con una bomba.
                slots[i].ClearMonster();
            }
        }
    }

    [ClientRpc]
    private void MonsterHealthSnapshotClientRpc(int slotIndex, int newHealth)
    {
        if (IsServer) return;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null || slotIndex < 0 || slotIndex >= slots.Count) return;
        var slot = slots[slotIndex];
        if (slot != null && slot.HasMonster())
        {
            int previousHealth = slot.GetMonsterData().health;
            slot.GetMonsterData().health = newHealth;
            GameManager.MarkRoomHealthSynced(slot.GetMonsterData()); // ya trae el +1 de Red Champions
            slot.UpdateHealthDisplay();
            // MonsterSlotManager.DamageMonster reproduce shake + flash rojo (PlayTakeDamageAnimation)
            // al aplicar daño, pero eso solo corre en el servidor — este snapshot solo sincronizaba
            // el número. Se reproduce la misma animación acá cuando la vida bajó (y el monstruo
            // sigue vivo; si murió, DefeatMonster ya maneja su propia transición por separado).
            if (newHealth < previousHealth && (newHealth > 0 || slot.IsItemSlot)) // The Revenant: también el golpe que lo mata (no sale del espacio)
            {
                slot.PlayTakeDamageAnimation();
            }
        }
    }

    /// <summary>
    /// GameManager.HealPlayer ya se sincroniza solo (OnPlayerHealthChanged está mirrored), pero
    /// MonsterSlotManager.HealMonster no dispara ningún evento — y el polling normal de vida
    /// (arriba, en Update()) solo vigila el slot en combate activo, que al final del turno ya
    /// no existe. Sin esto, la curación de monstruos a fin de turno solo se veía en la pantalla
    /// del host.
    /// </summary>
    private void Server_OnTurnEndHealingApplied()
    {
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return;
        var healths = slots.Select(s => (s != null && s.HasMonster()) ? s.GetMonsterData().health : -1).ToArray();
        AllMonsterHealthSnapshotClientRpc(healths);
    }

    [ClientRpc]
    private void AllMonsterHealthSnapshotClientRpc(int[] healths)
    {
        if (IsServer) return;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return;
        for (int i = 0; i < slots.Count && i < healths.Length; i++)
        {
            var slot = slots[i];
            if (slot != null) slot.HealCoveredMonstersToFull(); // fin de turno: los tapados también recuperan su vida
            if (slot != null && slot.HasMonster() && healths[i] >= 0)
            {
                slot.GetMonsterData().health = healths[i];
                GameManager.MarkRoomHealthSynced(slot.GetMonsterData()); // ya trae el +1 de Red Champions
                slot.UpdateHealthDisplay();
            }
        }
    }
}
