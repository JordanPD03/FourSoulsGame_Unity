using UnityEngine;
using System.Collections.Generic;
using System.Collections;
using System;
using DG.Tweening;
using UnityEngine.UI;
using Unity.Netcode;

/// <summary>
/// GameManager centralizado que controla el flujo del juego
/// Preparado para multiplayer: separa lógica de vista y emite eventos
/// </summary>
public partial class GameManager : MonoBehaviour
{
    // Singleton
    public static GameManager Instance { get; private set; }

    // Estado del juego
    [Header("Game State")]
        [SerializeField] private GamePhase currentPhase = GamePhase.Start;
    [SerializeField] private int currentPlayerIndex = 0;
    
    // Jugadores
    [Header("Players")]
    [SerializeField] private List<PlayerData> players = new List<PlayerData>();
    
    // Mazos
    [Header("Decks")]
    [SerializeField] private List<CardData> lootDeck = new List<CardData>();
    [SerializeField] private List<CardData> treasureDeck = new List<CardData>();
    [SerializeField] private List<CardData> monsterDeck = new List<CardData>();
    
    // Configuraciones de mazos (ScriptableObjects)
    [Header("Deck Configurations")]
    [Tooltip("Configuración del mazo de Loot (con cantidades por carta)")]
    [SerializeField] private DeckConfiguration lootDeckConfig;
    [Tooltip("Configuración del mazo de Treasure")]
    [SerializeField] private DeckConfiguration treasureDeckConfig;
    [Tooltip("Configuración del mazo de Monster")]
    [SerializeField] private DeckConfiguration monsterDeckConfig;
    [Tooltip("Configuración del mazo de habitaciones (si está vacía se carga Resources/DeckConfigs/RoomDeckConfig)")]
    [SerializeField] private DeckConfiguration roomDeckConfig;
    
    [Header("Game Start Settings")]
    [Tooltip("Cartas que cada jugador roba al inicio de la partida")]
    [SerializeField] private int startingHandSize = 3;
    [Tooltip("Monedas que cada jugador recibe al inicio")]
    [SerializeField] private int startingCoins = 3;
    
    // Pilas de descarte
    [Header("Discard Piles")]
    [SerializeField] private List<CardData> lootDiscard = new List<CardData>();
    [SerializeField] private List<CardData> treasureDiscard = new List<CardData>();
    [SerializeField] private List<CardData> monsterDiscard = new List<CardData>();
    
    // Monstruos activos en el tablero
    [Header("Active Cards")]
    [SerializeField] private List<CardData> activeMonsters = new List<CardData>();

    [Header("Shop (Treasure)")]
    [SerializeField] private int initialShopSlots = 2;
    [SerializeField] private int maxShopSlots = 4;
    /// <summary>Tope real de espacios de tienda: ya no 4 (la escena); se crean más espacios y la fila se achica.</summary>
    private int ShopSlotsCap => Mathf.Max(maxShopSlots, 10);
    [SerializeField] private List<CardData> shopRevealed = new List<CardData>();
    
    // Configuración
    [Header("Game Rules")]
    [SerializeField] private int maxHandSize = 10;
    [SerializeField] private int soulsToWin = 4;
    
    // Referencias UI
    [Header("UI References")]
    [SerializeField] private PlayerHandUI playerHandUI;
    [SerializeField] private GameObject cardPrefab;
    [SerializeField] private Sprite cardBackSprite;
    [SerializeField] private RectTransform animationLayer;
    [SerializeField] private TurnAnnouncerUI turnAnnouncerUI; // Referencia al anunciador de turnos
    [SerializeField] private DiceRollerUI diceRollerUI;       // UI del lanzamiento de dado
    [Header("Selection Overlay (Optional)")]
    [SerializeField] private Image selectionDimOverlay;       // Panel semitransparente para enfocar la mano durante selección
    
    [Header("Draw Animation Settings")]
    [SerializeField] private Vector2 animCardSize = new Vector2(220, 308);
    [SerializeField] private bool usePrefabSizeForAnim = true;
    [SerializeField] [Range(0.1f, 1.0f)] private float prefabSizeAnimScale = 0.4f;
    [SerializeField] private float slideDuration = 0.6f;
    [SerializeField] private Ease slideEase = Ease.InQuad;
    [SerializeField] private float appearScale = 0.9f;
    [SerializeField] private float appearDuration = 0.2f;
    
    private bool isDrawing = false;
    private float _drawingSince; // si la animación de robo se cortó a medias, isDrawing quedaba en true y el paso de looteo no volvía a ocurrir
    private int turnTimerPauseCount = 0; // contador de pausas anidadas
    // Posición de inicio pendiente para la animación de monedas (si se desea origen específico)
    private Vector2? pendingCoinAnimStartScreenPos = null;
    private bool pendingCoinShouldDelay = false;
    
    [Header("Turn Timer")]
    [SerializeField] private bool useTurnTimer = true;
    [Tooltip("Duración del turno en segundos (derivado automáticamente de minutos/segundos)")]
    [HideInInspector] [SerializeField] private float turnDurationSeconds = 300f; // 5 minutos
    [Tooltip("Minutos por turno (solo editor)")]
    [Min(0)] [SerializeField] private int turnMinutes = 5;
    [Tooltip("Segundos por turno (0-59, solo editor)")]
    [Range(0,59)] [SerializeField] private int turnSeconds = 0;
    private float turnTimeRemaining = 0f;
    private bool turnTimerActive = false;
    
    // Eventos del sistema de turnos (para UI y networking)
    public event Action<GamePhase> OnPhaseChanged;
    public event Action<int> OnPlayerTurnChanged;
    public event Action<PlayerData, CardData> OnCardDrawn;
    public event Action<PlayerData, CardData> OnCardPlayed;
    public event Action<PlayerData, CardData> OnCardDiscarded;
    public event Action<PlayerData, int> OnPlayerHealthChanged;  // Player, nueva vida
    public event Action<PlayerData, int> OnPlayerCoinsChanged;   // Player, nuevas monedas
    public event Action<PlayerData, int> OnPlayerAttackChanged;  // Player, nuevo ataque (buffs temporales, p.ej. Blood Lust)
    public event Action<CardData> OnMonsterAttackChanged;        // Carta del monstruo cuyo attackDamage cambió (buff temporal)
    /// <summary>Yum Heart: un jugador (p) o monstruo recibió / perdió el escudo que previene la próxima instancia de daño.</summary>
    public event Action<PlayerData, CardData, bool> OnDamageShieldChanged;
    // Se dispara cuando un objeto ACTIVO se usa (UseActiveItem/ResolveActiveItemWithTarget).
    // Distinto de OnCardPlayed (que TAMBIÉN se dispara acá, para que PlayerBoardDisplay siga
    // refrescando el tablero como siempre) porque Server_OnCardPlayedGeneric ignora cualquier
    // carta que no sea Loot — sin este evento dedicado, ningún observador remoto se enteraba
    // de que un objeto quedó tapeado (isReady=false).
    // Un jugador (local de este proceso) empezó a elegir el objetivo de una carta/objeto/habilidad.
    // NetworkGameBridge lo usa para mostrarle a los demás qué está usando mientras elige.
    public event Action<PlayerData, CardData> OnTargetingStarted;
    public event Action<PlayerData, CardData> OnItemActivated;
    // Se dispara cuando un objeto activo se RECARGA (isReady false -> true), sea por el default
    // (inicio del turno del dueño, ProcessStartTurnEffects) o por un flag especial como
    // rechargeAtEndOfOwnerTurn (Blood Lust, ProcessEndTurnEffects). ProcessStartTurnEffects/
    // ProcessEndTurnEffects corren SOLO en el servidor — sin este evento, la recarga (y el
    // volteo de la carta a vertical) nunca llegaba a las pantallas de los demás jugadores.
    public event Action<PlayerData, CardData> OnItemRecharged;
    // Un objeto PASIVO disparó su efecto automáticamente (p.ej. Lazarus' Rags al morir). A
    // diferencia de OnItemActivated (que requiere que el dueño haga click en "Usar"), esto
    // nunca pasa por ninguna UI local — todos los jugadores, incluido el dueño, necesitan un
    // aviso de qué pasó.
    public event Action<PlayerData, CardData> OnPassiveItemTriggered;
    // Los contadores sobre un objeto (ej: The Bone) cambiaron, sin que necesariamente cambie
    // isReady (poner un contador SÍ tapea el objeto vía OnItemActivated, pero gastar
    // contadores en una habilidad PaidActive no tapea nada) — evento propio para que el badge
    // de contador en el tablero se refresque en todas las pantallas.
    public event Action<PlayerData, CardData> OnItemCountersChanged;
    public event Action<PlayerData, CardData> OnSoulCollected;   // Player, alma recolectada
    public event Action<PlayerData> OnPlayerDamaged;
    public event Action<PlayerData> OnPlayerDied;
    public event Action<PlayerData> OnPlayerWon;
    public event Action<float, float> OnTurnTimerUpdated; // remaining, total
    public event Action OnTurnTimerExpired;
    public event Action<int> OnDiceRolled; // Resultado de dado (1..N)
    // Prototipo de red: se dispara cuando la mano de un jugador cambia de tamaño sin pasar
    // por OnCardDrawn/OnCardPlayed/OnCardDiscarded (caso de manos ajenas, donde solo se
    // sincroniza el conteo, nunca el contenido). PlayerBoardDisplay lo usa para refrescar
    // el abanico de mini-cartas boca abajo de los demás jugadores.
    public event Action<PlayerData> OnHandCountChanged;

    // Combate (estado de bloqueo y límites de ataques)
    public event Action<PlayerData, MonsterSlot> OnCombatStarted;
    public event Action<PlayerData, MonsterSlot> OnCombatEnded;
    public event Action<List<CardData>> OnShopUpdated; // Lista de cartas reveladas (puede contener null en slots vacíos)
    public event Action<PlayerData, CardData, int> OnTreasurePurchased; // player, card, slotIndex (-1 si desde mazo)
    // Se dispara cuando el contenido VISIBLE de un slot de monstruo cambia fuera de una tirada
    // de combate normal (colocar un overlay desde el mazo, o derrotar/reponer un monstruo por
    // CUALQUIER vía — combate, bomba, efecto de carta). NetworkGameBridge lo usa para avisar de
    // inmediato a los demás clientes, sin depender de que haya un combate (isInCombat) en curso
    // que dispare el mirror de "combate terminado" — una bomba o efecto puede matar un monstruo
    // sin pasar nunca por BeginCombat/EndCombat, y antes eso no sincronizaba el slot para nadie.
    public event Action<MonsterSlot> OnMonsterSlotContentChanged;

    /// <summary>Wrapper público para que MonsterSlotManager (clase separada) pueda disparar el evento de arriba.</summary>
    public void NotifyMonsterSlotContentChanged(MonsterSlot slot)
    {
        OnMonsterSlotContentChanged?.Invoke(slot);
    }
    // Disparados por ApplyDeathPenaltiesRoutine (vía BeginLootDiscardSelection/BeginItemDiscardSelection)
    // cuando un jugador necesita elegir qué descartar por penalización de muerte. NetworkGameBridge
    // los usa para avisarle a ESE jugador específico (si no es el local) que debe elegir en su
    // propia pantalla.
    public event Action<PlayerData> OnLootDiscardSelectionBegan;
    public event Action<PlayerData> OnItemDiscardSelectionBegan;
    // Disparados cuando la selección se resuelve por TIMEOUT (nadie eligió a tiempo) para que
    // el cliente remoto afectado sepa que debe cerrar su UI local — la resolución interactiva
    // (ConfirmLootDiscardSelection/ConfirmItemDiscardSelection) ya la cierra por su cuenta
    // desde el lado del cliente, esto solo cubre el caso de timeout.
    public event Action<PlayerData> OnLootDiscardSelectionTimedOut;
    public event Action<PlayerData> OnItemDiscardSelectionTimedOut;
    // Se dispara al final de ProcessEndTurnEffects, después de curar a todos los jugadores y
    // monstruos a vida completa (regla oficial de fin de turno). Sin parámetros porque afecta a
    // todos por igual — NetworkGameBridge lo usa para mandar un snapshot de vida de monstruos a
    // los demás clientes (el polling normal solo vigila el slot en combate activo, y acá no hay
    // ningún combate en curso).
    public event Action OnTurnEndHealingApplied;
    // Se dispara cuando ApplyDeathPenaltiesRoutine descarta una carta de Loot de la mano del
    // jugador (automático con 1 sola opción, o tras elegir/timeout con varias). A diferencia de
    // jugar una carta, este descarte NUNCA dispara OnCardPlayed, así que CardPlayedAtIndexClientRpc
    // (el único mecanismo que hasta ahora sacaba una carta de la mano MIRRORED en red) nunca
    // corría acá — la mano de red del jugador (la propia, si es remoto, y el conteo que ven los
    // demás) nunca se achicaba, dejando el abanico desincronizado.
    // El int es el ÍNDICE que tenía la carta en la mano del servidor antes de descartarla: los clientes
    // deben sacar ESA posición (no la primera con el mismo cardId) o su orden de mano diverge.
    public event Action<PlayerData, CardData, int> OnDeathPenaltyLootDiscarded;
    // Mismo problema que arriba pero para el objeto no eterno destruido por la penalización de
    // muerte: player.activeItems/passiveItems.Remove(...) solo muta la copia LOCAL del proceso
    // que corre ApplyDeathPenaltiesRoutine (el servidor). Ni los observadores ni el propio
    // jugador remoto (viendo su propio tablero) tenían forma de enterarse — Network_MirrorCardDiscarded
    // solo agrega la carta a la pila de descarte, nunca la saca de activeItems/passiveItems.
    // El float[3] (worldPos) es la posición en el tablero desde donde debe salir volando el
    // item hacia el descarte — calculada en el servidor ANTES de sacarlo de activeItems/
    // passiveItems (después ya no hay de dónde leerla). Se manda a los observadores para que
    // TAMBIÉN puedan animar el vuelo en su propia pantalla (antes solo el servidor lo hacía
    // localmente — todos los demás dependían del watchdog de 2.5s, sin ninguna animación real).
    public event Action<PlayerData, CardData, Vector3> OnDeathPenaltyItemDiscarded;
    // Se dispara UNA VEZ, después de que un jugador terminó de pagar TODAS sus penalizaciones
    // de muerte (moneda, loot, objeto). Corre siempre en el servidor (ApplyDeathPenaltiesRoutine
    // es server-only). Usado por objetos pasivos con trigger de muerte (p.ej. Lazarus' Rags:
    // "cada vez que mueras, después de pagar las penalizaciones, gana +1 tesoro").
    public event Action<PlayerData> OnDeathPenaltyPaid;

    private bool isInCombat = false;
    private PlayerData combatPlayer = null;
    private MonsterSlot combatSlot = null;
    private bool combatAwaitingRoll = false;   // true cuando el jugador puede solicitar la siguiente tirada
    private bool combatIsRolling = false;      // true durante la resolución de una tirada
    private int combatRollAttackBonus = 0;      // +ataque que solo vale para la tirada de ataque en curso (Curved Horn)
    private bool combatRollRequested = false;  // bandera para avanzar a la siguiente tirada
    // Anuncios de turno: no anunciar hasta que el setup esté completo (tras selección de personaje)
    private bool isReadyForTurnAnnouncements = false;
    public bool IsReadyForTurnAnnouncements => isReadyForTurnAnnouncements;
    // Ataques restantes por turno por jugadorId
    private System.Collections.Generic.Dictionary<int, int> remainingAttacksByPlayer = new System.Collections.Generic.Dictionary<int, int>();

    // Selección de descarte (muerte): estado para elegir carta de Loot
    private bool awaitingLootDiscardSelection = false;
    // Descarte en bloque (exceso de mano): cuántas cartas faltan por elegir y cuáles ya están marcadas
    private int _lootDiscardNeeded = 1;
    private int _lootPromptKind; // 0 = descartar, 1 = poner sobre el mazo de Loot (Incubus), 2 = descartar para lootear (Forever Alone)
    public int LootPromptKind => _lootPromptKind;
    private string LootPromptText(int needed, bool more = false)
    {
        if (_lootPromptKind == 1) return "Elige una carta de tu mano: va sobre el mazo de Loot";
        if (_lootPromptKind == 2) return "Elige una carta de Loot de tu mano para descartarla";
        if (_lootPromptKind == 3) return "Guppy's Head: elige la carta de Loot de tu mano que das";
        if (_lootPromptKind == 5) return "Divorce Papers: elige una carta de Loot de tu mano para dar";
        if (_lootPromptKind == 6) return "Distant Admiration: elige una carta de Loot de tu mano para dar";
        if (_lootPromptKind == 4) return _lootDiscardPicked.Count > 0 ? $"Goat Head: elige las cartas a descartar ({_lootDiscardPicked.Count} elegidas)" : "Goat Head: elige las cartas a descartar y pulsa Listo";
        if (more) return needed > 1 ? $"Descarta {needed} cartas más" : "Descarta 1 carta más";
        return needed > 1 ? $"Descarta {needed} cartas" : "Descarta una carta";
    }
    private readonly List<CardData> _lootDiscardPicked = new List<CardData>();
    public int LootDiscardNeeded => _lootDiscardNeeded;
    public bool IsLootDiscardPicked(CardData c) => c != null && _lootDiscardPicked.Contains(c);
    public bool HasLootDiscardPicks => _lootDiscardPicked.Count > 0;
    private System.Action<CardData> onLootDiscardSelected = null;
    private PlayerData lootSelectionPlayer = null;
    private CardData pendingLootSelectionCandidate = null;

    // Todo el estado de arriba (y su equivalente para objetos) es GLOBAL, no por jugador — dos
    // muertes casi simultáneas (p.ej. una fuera de combate por bomba y otra en combate, o dos
    // bombas seguidas que matan a dos jugadores distintos) podían correr ApplyDeathPenaltiesRoutine
    // en paralelo y pisarse esos campos compartidos entre sí, dejando awaitingLootDiscardSelection/
    // awaitingItemDiscardSelection en un estado inconsistente que bloqueaba EndCurrentTurn para
    // siempre. Este lock serializa: la segunda muerte espera a que la primera penalización
    // termine del todo antes de arrancar la suya.
    private bool _deathPenaltyInProgress = false;

    // Monedas: animación pendiente esperando llegada al descarte (para Loot)
    private bool pendingCoinWaitForDiscard = false;
    /// <summary>La animación de monedas espera a que la carta de Loot llegue al descarte (el sonido también debe esperar).</summary>
    internal bool CoinGainAnimDeferred => pendingCoinWaitForDiscard && _suppressCoinGainAnim == 0 && CoinGainAnimator.Instance != null;
    
    [Header("Dev/Testing")]
    [Tooltip("Simular que la mano local siempre muestra la del jugador actual al cambiar de turno")]
    public bool simulateLocalHandFollowsCurrentTurn = true;
    // Control de supresión visual de la pila de descarte hasta que termine la animación
    private readonly System.Collections.Generic.Dictionary<CardType, int> _discardVisualSuppressCount = new System.Collections.Generic.Dictionary<CardType, int>();
    private PlayerData pendingCoinPlayer = null;
    private int pendingCoinAmount = 0;

    // Selección de descarte (muerte): estado para elegir OBJETO no eterno (activo/pasivo)
    private bool awaitingItemDiscardSelection = false;
    private System.Action<CardData> onItemDiscardSelected = null;
    private PlayerData itemSelectionPlayer = null;

    // Ataque al tope del mazo de Monstruos → colocar overlay en un slot
    private bool awaitingDeckOverlayPlacement = false;
    private CardData pendingDeckOverlayMonster = null;
    private PlayerData pendingDeckOverlayPlayer = null;

    private void Awake()
    {
        // Singleton pattern
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
    // Startup logs pruned for cleanliness
        EnsureUISingletons();
        InitGameLog(); // registro de la partida para el chat
        ChatUI.Ensure();
        OnSoulCollected += AnimateLostSoulToSouls; // Lost Soul: vuela de la mano/abanico a las almas (servidor y clientes)
        // Vista de la cadena de efectos (se construye sola en runtime).
        if (GetComponent<ChainUI>() == null) gameObject.AddComponent<ChainUI>();
        if (GetComponent<DeckRearrangeUI>() == null) gameObject.AddComponent<DeckRearrangeUI>();
        if (GetComponent<RoomChangePromptUI>() == null) gameObject.AddComponent<RoomChangePromptUI>();
        if (GetComponent<RoomUI>() == null) gameObject.AddComponent<RoomUI>();
        if (GetComponent<ShopPriceBinder>() == null) gameObject.AddComponent<ShopPriceBinder>();
        if (GetComponent<DeckTargetBinder>() == null) gameObject.AddComponent<DeckTargetBinder>();
        if (GetComponent<DiscardBrowserUI>() == null) gameObject.AddComponent<DiscardBrowserUI>();
        OnCombatStarted += ShowCombatMarker;
        OnCombatEnded += (pl, sl) => HideCombatMarker();
        
        // Suscribirse a eventos del TurnAnnouncer si está asignado
        TrySubscribeTurnAnnouncer();

        if (NetworkManager.Singleton == null)
        {
            // Sin NetworkManager en escena: comportamiento local/hotseat de siempre.
            InitializeGame();
        }
        else
        {
            // Modo en red (prototipo): asegurar jugadores base, pero esperar a que
            // NetworkGameBridge llame a InitializeGame() cuando el servidor arranque
            // (host = servidor autoritativo; los clientes esperan datos sincronizados).
            EnsurePlayersInitialized();
        }

        // Inicializar sistema de pila/priority si existe en escena; si no, crearlo.
        if (EffectStackManagerInstance == null)
        {
            var stackGO = new GameObject("EffectStackManager");
            EffectStackManagerInstance = stackGO.AddComponent<EffectStackManager>();
        }
    }

    // Referencia al manejador de pila de efectos
    public EffectStackManager EffectStackManagerInstance { get; private set; }

    private void EnsureUISingletons()
    {
        // UIRegistry
        if (UIRegistry.Instance == null)
        {
            var go = new GameObject("UIRegistry");
            go.AddComponent<UIRegistry>();
        }
        // CoinGainAnimator
        if (CoinGainAnimator.Instance == null)
        {
            var go2 = new GameObject("CoinGainAnimator");
            var anim = go2.AddComponent<CoinGainAnimator>();
            // Si no se asigna manualmente, usará GameManager.animationLayer por defecto
        }

        // Registrar cualquier PlayerStatsUI existente (por si Start() corrió antes de crear el UIRegistry)
        if (UIRegistry.Instance != null)
        {
            var allStats = FindObjectsByType<PlayerStatsUI>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID);
            foreach (var stats in allStats)
            {
                UIRegistry.Instance.RegisterPlayerStats(stats.playerIndex, stats);
            }
        }
    }

    private void TrySubscribeTurnAnnouncer()
    {
    // Pruned verbose log
        if (turnAnnouncerUI == null)
        {
            Debug.LogWarning("[GameManager] TurnAnnouncerUI es NULL, no se puede suscribir");
            return;
        }
    // Pruned verbose log
        // Evitar dobles suscripciones: quitar por si acaso y volver a añadir
        turnAnnouncerUI.OnAnimationStarted -= HandleTurnBannerStarted;
        turnAnnouncerUI.OnAnimationComplete -= HandleTurnBannerCompleted;
        turnAnnouncerUI.OnAnimationStarted += HandleTurnBannerStarted;
        turnAnnouncerUI.OnAnimationComplete += HandleTurnBannerCompleted;
    // Pruned verbose log
    }

    private void OnValidate()
    {
        // Mantener coherencia: calcular segundos desde los campos de minutos/segundos del editor
        if (turnMinutes < 0) turnMinutes = 0;
        if (turnSeconds < 0) turnSeconds = 0;
        if (turnSeconds > 59) turnSeconds = 59;
        turnDurationSeconds = (turnMinutes * 60f) + turnSeconds;
    }

    private void Update()
    {
        if (NetworkManager.Singleton == null || NetworkManager.Singleton.IsServer) { UpdateDeckRearrangeTimeout(); UpdateRoomPromptTimeout(); UpdateCardDecisionTimeout(); ReconcileExtraLootPlays(); ReconcileExtraAttacks(); CheckShopHiddenCurses(); }
        ReconcilePassiveMaxHealth();
        ReconcilePassiveAttack();
        ReconcileRoomMonsterHealth(); // Red Champions
        TickRequiem(); // lote T: espacios de The Revenant, silencios de Dead Weight
        // Watchdog: si una pila de descarte lleva suprimida (esperando que un vuelo la
        // desbloquee al terminar) más de lo que cualquier animación real debería tardar, algo
        // se perdió en el camino (p.ej. un descarte en red que no tiene ningún vuelo asociado
        // en este cliente) — se libera igual para no dejarla trabada para siempre.
        if (_discardSuppressStartTime.Count > 0)
        {
            System.Collections.Generic.List<CardType> expired = null;
            foreach (var kvp in _discardSuppressStartTime)
            {
                if (GameClock.Now - kvp.Value > DiscardSuppressWatchdogSeconds)
                {
                    (expired ??= new System.Collections.Generic.List<CardType>()).Add(kvp.Key);
                }
            }
            if (expired != null)
            {
                foreach (var type in expired)
                {
                    Debug.LogWarning($"[GameManager][DIAG] Watchdog: supresión de descarte de {type} llevaba más de {DiscardSuppressWatchdogSeconds}s sin resolverse, se libera.");
                    ForceClearDiscardSuppression(type);
                }
            }
        }

        // ========== CONTROLES DE PRUEBA (TEMPORAL) ==========
        PlayerData testPlayer = GetCurrentPlayer();
        if (testPlayer == null) return;

        // Prototipo de red: el temporizador solo lo controla el lado autoritativo
        // (sin red = comportamiento local de siempre; en red, solo el servidor/host).
        // Los clientes reciben el valor ya calculado por NetworkGameBridge (mirror) y
        // no deben tickearlo ni expirarlo por su cuenta, o divergirían del servidor.
        bool isAuthoritative = NetworkManager.Singleton == null || NetworkManager.Singleton.IsServer;

        // Temporizador de turno
        if (turnTimerActive && isAuthoritative)
        {
            WatchStuckTurnTimer();
            WatchStuckDrawPhase();
            // Pausar durante animaciones/eventos críticos
            if (turnTimerPauseCount <= 0)
            {
                turnTimeRemaining -= Time.deltaTime;
            }
            if (turnTimeRemaining < 0f) turnTimeRemaining = 0f;
            OnTurnTimerUpdated?.Invoke(turnTimeRemaining, turnDurationSeconds);

            if (turnTimeRemaining <= 0f)
            {
                turnTimerActive = false;
                OnTurnTimerExpired?.Invoke();
                _turnTimeExpired = true; // si el turno no puede terminar ya (combate, cadena, consulta de habitación...), se reintenta al quedar todo resuelto
                _expiredIdleSince = -1f;
                EndCurrentTurn();
                return;
            }
        }
        // Tiempo agotado con el fin de turno bloqueado: en cuanto la pelea, la habitación y los eventos/maldiciones se resuelven, el turno pasa solo
        if (_turnTimeExpired && isAuthoritative)
        {
            if (TurnBusyForExpiredEnd()) _expiredIdleSince = -1f;
            else
            {
                if (_expiredIdleSince < 0f) _expiredIdleSince = GameClock.Now;
                else if (GameClock.Now - _expiredIdleSince >= 0.75f) { _expiredIdleSince = -1f; EndCurrentTurn(); }
            }
        }

        if (ChatUI.IsTyping) return; // escribiendo en el chat: sin atajos de prueba
        if (!Application.isEditor) return; // atajos de prueba (H, J, K, L, N, M, U, I, T, R) solo en el editor, nunca en el juego compilado

        // VIDA
        if (Input.GetKeyDown(KeyCode.H))
            DamagePlayer(testPlayer, 1);  // H = -1 vida
        
        if (Input.GetKeyDown(KeyCode.J))
            HealPlayer(testPlayer, 1);    // J = +1 vida

        // MONEDAS
        if (Input.GetKeyDown(KeyCode.K))
            ChangePlayerCoins(testPlayer, -1);  // K = -1 moneda
        
        if (Input.GetKeyDown(KeyCode.L))
            ChangePlayerCoins(testPlayer, +1);  // L = +1 moneda

        // ALMAS
        if (Input.GetKeyDown(KeyCode.N))
        {
            // N = +1 alma
            CardData soul = new CardData(
                id: 999 + testPlayer.activeItems.Count,
                name: $"Test Soul {testPlayer.activeItems.Count + 1}",
                type: CardType.Soul,
                spritePath: ""
            );
            CollectSoul(testPlayer, soul);
        }

        if (Input.GetKeyDown(KeyCode.M))
        {
            // M = -1 alma (remover última)
            var souls = testPlayer.activeItems.FindAll(c => c.cardType == CardType.Soul);
            if (souls.Count > 0)
            {
                testPlayer.activeItems.Remove(souls[souls.Count - 1]);
                
            }
        }

        // VIDA MÁXIMA (Bonus)
        if (Input.GetKeyDown(KeyCode.U))
        {
            testPlayer.maxHealth++;
            OnPlayerHealthChanged?.Invoke(testPlayer, testPlayer.health);
            
        }

        if (Input.GetKeyDown(KeyCode.I))
        {
            if (testPlayer.maxHealth > 1)
            {
                testPlayer.maxHealth--;
                if (testPlayer.health > testPlayer.maxHealth)
                    testPlayer.health = testPlayer.maxHealth;
                OnPlayerHealthChanged?.Invoke(testPlayer, testPlayer.health);
                
            }
        }

        // PASAR DE TURNO
        if (Input.GetKeyDown(KeyCode.T)) // T = Turno (Terminar turno)
        {
            if (CanPerformAction(testPlayer, "EndTurn"))
            {
                
                EndCurrentTurn();
            }
            else
            {
                Debug.LogWarning($"[GameManager] No puedes terminar el turno durante la fase {currentPhase}");
            }
        }

        // LANZAR DADO (prueba)
        if (Input.GetKeyDown(KeyCode.R)) // R = Roll dice 1d6
        {
            
            RollDice(6, result =>
            {
                
            });
        }
        // ====================================================
    }

    private bool _turnBannerShowing;
    private float _timerStuckSince = -1f;

    /// <summary>
    /// Red de seguridad: si el temporizador sigue pausado pero no hay nada en curso (cadena, combate, dado, decisión, robo,
    /// revelado, selección...) durante un rato, se reanuda. Antes una pausa que nadie reanudaba lo dejaba congelado todo el turno.
    /// </summary>
    private void WatchStuckTurnTimer()
    {
        if (turnTimerPauseCount <= 0 || !turnTimerActive) { _timerStuckSince = -1f; return; }
        bool busy = Chain.IsRunning || isInCombat || IsCardDecisionOpen || _rollsInFlight > 0 || IsDiceRolling || _deckRearrange != null
            || isDrawing || TreasureRevealActive || _turnBannerShowing || awaitingDeckOverlayPlacement || _charEffectBusy > 0
            || _pvpTarget != null || _roomPrompt != null || DetonatorVoteActive || SoulFlightActive
            || (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)
            || (NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.HasPendingSelection);
        if (busy) { _timerStuckSince = -1f; return; }
        if (_timerStuckSince < 0f) { _timerStuckSince = GameClock.Now; return; }
        if (GameClock.Now - _timerStuckSince < 2f) return;
        Debug.LogWarning($"[GameManager][DIAG] Temporizador pausado sin nada en curso (pausas={turnTimerPauseCount}): se reanuda.");
        ResetTurnTimerPause();
        _timerStuckSince = -1f;
    }

    private float _drawStuckSince = -1f;

    /// <summary>
    /// Red de seguridad del paso de looteo: si el turno quedó en la fase de robo (sin cadena, decisión ni animación en curso),
    /// se vuelve a intentar el robo. Si la animación de robo se cortó y dejó 'isDrawing' en true, se libera.
    /// Sin esto el jugador activo no podía jugar, atacar ni pasar el turno.
    /// </summary>
    private void WatchStuckDrawPhase()
    {
        if (currentPhase != GamePhase.Draw || SetupIntroRunning || IsGameOver) { _drawStuckSince = -1f; return; }
        if (isDrawing && GameClock.Now - _drawingSince > 6f)
        {
            Debug.LogWarning("[GameManager][DIAG] La animación de robo quedó colgada: se libera.");
            isDrawing = false;
        }
        bool busy = isDrawing || _turnBannerShowing || Chain.IsRunning || IsCardDecisionOpen || _charEffectBusy > 0 || _deathPenaltyInProgress
            || awaitingLootDiscardSelection || awaitingItemDiscardSelection || TreasureRevealActive;
        if (busy) { _drawStuckSince = -1f; return; }
        if (_drawStuckSince < 0f) { _drawStuckSince = GameClock.Now; return; }
        if (GameClock.Now - _drawStuckSince < 3f) return;
        _drawStuckSince = -1f;
        Debug.LogWarning("[GameManager][DIAG] El turno quedó en la fase de robo sin nada en curso: se vuelve a robar.");
        TryDrawCardWithAnimation();
    }

    private void HandleTurnBannerStarted()
    {
        _turnBannerShowing = true;
        PauseTurnTimer();
    }

    private void HandleTurnBannerCompleted()
    {
        _turnBannerShowing = false;
        ResumeTurnTimer();
    }

    public void PauseTurnTimer()
    {
        turnTimerPauseCount++;
        Debug.Log($"[GameManager][DIAG] PauseTurnTimer: turnTimerPauseCount={turnTimerPauseCount}");
    }

    public void ResumeTurnTimer()
    {
        turnTimerPauseCount = Mathf.Max(0, turnTimerPauseCount - 1);
        Debug.Log($"[GameManager][DIAG] ResumeTurnTimer: turnTimerPauseCount={turnTimerPauseCount}");
    }

    // Forzar que el temporizador no quede pausado por error
    private void ResetTurnTimerPause()
    {
        turnTimerPauseCount = 0;
    }

    /// <summary>
    /// Inicializa el juego con jugadores y mazos.
    /// Internal (en vez de private) para que NetworkGameBridge pueda dispararlo
    /// en el servidor/host cuando arranca una sesión en red.
    /// </summary>
    internal void InitializeGame()
    {
        // Asegurar que exista al menos un jugador y que tengan nombres válidos
        EnsurePlayersInitialized();
        // (Log removido) players.Count

        // En red, NetworkGameBridge conduce su propio flujo de selección de personajes
        // (cada jugador elige el suyo desde su pantalla) y llama a ContinueGameSetup()
        // cuando termina. La pantalla local de CharacterSelectionUI no se usa en este modo.
        if (NetworkManager.Singleton != null)
        {
            return;
        }

        // Iniciar selección de personajes antes de continuar
        CharacterSelectionUI csUI = CharacterSelectionUI.Instance;
        if (csUI == null)
        {
            csUI = FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include);
        }
        if (csUI != null)
        {
            if (!csUI.gameObject.activeSelf)
            {
                csUI.gameObject.SetActive(true);
            }
            csUI.StartCharacterSelection(players, OnCharacterSelectionComplete);
        }
        else
        {
            Debug.LogWarning("[GameManager] CharacterSelectionUI no encontrado, continuando sin selección de personajes");
            ContinueGameSetup();
        }
    }
    
    /// <summary>
    /// Se dispara dentro de ContinueGameSetup() justo después de que los mazos quedan
    /// listos (recién mezclados, o recién aplicados por red), y con los personajes ya
    /// asignados. NetworkGameBridge se suscribe a esto (solo actúa en el servidor) para
    /// capturar el orden de los mazos + personajes y enviarlos a los clientes antes de
    /// que el resto del setup (ítems eternos, slots de monstruos, tienda, manos) consuma
    /// esos mazos. Se dispara igual en el cliente al correr su propio ContinueGameSetup(),
    /// pero ahí no tiene efecto (el bridge solo actúa si NetworkManager.Singleton.IsServer).
    /// </summary>
    public event Action OnReadyForNetworkSync;

    /// <summary>
    /// Llamado cuando todos los jugadores han seleccionado sus personajes
    /// </summary>
    private void OnCharacterSelectionComplete()
    {
        ContinueGameSetup();
    }

    // true cuando los mazos ya fueron aplicados externamente (sincronizados por red)
    // en vez de generados/mezclados localmente. Ver ApplySyncedDecks().
    private bool networkDecksApplied = false;

    /// <summary>
    /// Continúa con la configuración del juego después de la selección de personajes.
    /// Internal para que NetworkGameBridge pueda dispararlo en cada cliente una vez
    /// aplicó los personajes y mazos sincronizados desde el servidor.
    /// </summary>
    internal void ContinueGameSetup()
    {
        ShopCursesArmed = false;
        _deathOrderQueue.Clear();
        _shopFromServer = false;
        // Crear y mezclar mazos (se omite si ya fueron sincronizados por red, para
        // no pisar el orden ya acordado con el servidor)
        if (!networkDecksApplied && !_decksPrepared)
        {
            CreateTestCards();
        }

        // Almas globales: el servidor (u offline) sortea 3; el cliente usa las que le mandó el servidor
        PrepareBonusSouls();

        // Punto de sincronización de red: mazos listos (mezclados o ya aplicados) y
        // personajes ya asignados, pero todavía sin consumir por el resto del setup.
        OnReadyForNetworkSync?.Invoke();

        // Otorgar ítems eternos de personaje a cada jugador para que sean funcionales/visibles
        // Estado inicial de la habilidad del personaje: lista para TODOS (los que aún no tuvieron turno
        // también pueden responder fuera de turno). Se hace explícito acá en vez de confiar en el
        // inicializador del campo.
        foreach (var pl in players)
        {
            if (pl == null) continue;
            pl.characterAbilityReady = true;
            pl.lootPlaysRemaining = 0;
        }
        GrantCharacterEternals();

        // Llenar los slots iniciales de monstruos ahora que los mazos existen
        if (MonsterSlotManager.Instance != null)
        {
            MonsterSlot.MuteRevealUntil = Time.unscaledTime + 1f; // reparto inicial (a la vez que las almas bonus): sin rugidos
            MonsterSlotManager.Instance.FillInitialSlots();
        }

        // Inicializar tienda de tesoros
        InitializeShop(initialShopSlots);

        // Almas globales: primero se presentan en el centro; recién al terminar se reparte y empieza la partida
        if (_bonusSouls.Count > 0 && Camera.main != null)
        {
            StartCoroutine(BonusSoulsIntroThenFinish(FinishGameSetup));
            return;
        }
        FinishGameSetup();
        StartBonusSoulWatch();
    }

    /// <summary>Resto del setup: cartas y monedas iniciales, primera habitación y primer turno (tras la presentación de almas globales).</summary>
    private void FinishGameSetup()
    {
        _declaredWinnerId = -1;
        BoardCover.Reveal(); // sin almas globales (o si la presentación no lo hizo): el tablero aparece al empezar la partida
        // Dar cartas y monedas iniciales a cada jugador
        SetupStartingResources();

        // Construir la mano visual del jugador actual con las cartas iniciales
        RebuildCurrentPlayerHandUI();

        // Log removido
        // Comenzar el juego
        // Primera habitación (tras repartir cartas y monedas): se voltea la cima del mazo de habitaciones
        RevealInitialRoom();

        // Eden elige su objeto inicial (entre 3 cartas del mazo de Tesoros) ANTES de que empiece la partida
        PlayerData edenPlayer = null;
        if (!NetworkPrototypeHelper.IsRemoteClient && _edenItem == null) foreach (var pl in players) if (pl != null && pl.character == CharacterType.Eden) { edenPlayer = pl; break; }
        if (edenPlayer != null)
        {
            StartCoroutine(EdenPickThenStartRoutine(edenPlayer));
            return;
        }

        ApplyRoundOneDeath(); // primera ronda: todos empiezan "muertos" y reviven al empezar su turno
        StartPlayerTurn(0);
    }

    /// <summary>
    /// Agrega a cada jugador los objetos eternos definidos por su personaje (como tesoros pasivos/activos permanentes).
    /// </summary>
    private void GrantCharacterEternals()
    {
        StripForeignEternals(); // los asientos pudieron reordenarse después de un reparto anterior
        foreach (var p in players)
        {
            if (p == null) continue;
            var so = FindCharacterSO(p.character);
            if (so == null || so.eternalItems == null) continue;

            foreach (var itemSO in so.eternalItems)
            {
                if (itemSO == null) continue;
                // Seguridad: nunca otorgar dos veces el mismo eterno (si este método corriera 2 veces,
                // el jugador tendría 2 D6 y 2 botones de reroll en la ventana de tirada).
                if (p.activeItems.Exists(c => c != null && c.isEternal && c.cardId == itemSO.cardId)
                    || p.passiveItems.Exists(c => c != null && c.isEternal && c.cardId == itemSO.cardId))
                {
                    Debug.LogWarning($"[GameManager][DIAG] GrantCharacterEternals: {p.playerName} ya tenía el eterno '{itemSO.cardName}', se omite el duplicado.");
                    continue;
                }
                var data = itemSO.ToCardData();
                data.isEternal = true;
                // Añadir al set correspondiente
                if (data.isPassive) p.passiveItems.Add(data);
                else p.activeItems.Add(data);
                // Notificar para refrescar UI de items (PlayerBoardDisplay escucha OnCardPlayed)
                OnCardPlayed?.Invoke(p, data);
            }
            GrantEdenItem(p);
        }
    }

    internal CharacterDataSO GetCharacterSO(CharacterType type) => FindCharacterSO(type);

    /// <summary>La partida terminó (alguien ganó): nada más se puede hacer y el juego se congela.</summary>
    public bool IsGameOver { get; private set; }
    internal void SetGameOver() { IsGameOver = true; }

    private CharacterDataSO FindCharacterSO(CharacterType type)
    {
        var all = Resources.FindObjectsOfTypeAll<CharacterDataSO>();
        foreach (var c in all)
        {
            if (c != null && c.characterType == type) return c;
        }
        return null;
    }

    #region Shop Logic

    /// <summary>
    /// Inicializa la tienda revelando N cartas del mazo de tesoros.
    /// </summary>
    public void InitializeShop(int slots)
    {
        int clamped = Mathf.Clamp(slots, 1, ShopSlotsCap);
        if (NetworkPrototypeHelper.IsRemoteClient && _shopFromServer && shopRevealed.Count > 0)
        {
            // El servidor ya mandó su tienda (y quizás ya cambió por una maldición que volvió al mazo): se respeta esa
            for (int i = 0; i < clamped; i++) DrawTopTreasure(); // el mazo local avanza igual que en el servidor
            OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));
            return;
        }
        shopRevealed.Clear();
        for (int i = 0; i < clamped; i++)
        {
            var c = DrawTopTreasure();
            shopRevealed.Add(c);
        }
        OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));
        // Debug.Log($"[GameManager] Tienda inicializada con {clamped} slots");
    }

    /// <summary>
    /// Devuelve una copia de las cartas reveladas en la tienda.
    /// </summary>
    public List<CardData> GetShopCards()
    {
        return new List<CardData>(shopRevealed);
    }

    /// <summary>
    /// Intenta comprar una carta de la tienda en el slot indicado (costo 10 monedas).
    /// Reemplaza ese slot con la carta superior del mazo de tesoros.
    /// </summary>
    public bool TryBuyFromShopSlot(PlayerData player, int slotIndex, out string reason)
    {
        reason = null;
        if (player == null)
        {
            reason = "Jugador inválido"; return false;
        }
        if (!CanPerformAction(player, "Buy"))
        {
            reason = _purchasesThisTurn >= MaxPurchasesPerTurn(player) ? "Ya compraste este turno" : "No puedes comprar ahora"; return false;
        }
        if (slotIndex < 0 || slotIndex >= shopRevealed.Count)
        {
            reason = "Slot de tienda inválido"; return false;
        }
        var card = shopRevealed[slotIndex];
        if (card == null)
        {
            reason = "No hay carta en ese slot"; return false;
        }
        if (card.hiddenCurse)
        {
            reason = "Esta carta solo se obtiene comprando la cima del mazo"; return false; // Baby Haunt: vuelve al mazo
        }
        int price = GetTreasurePrice(player);
        bool pity = IsPityFree(player, false); // Pity for the Poor: este objeto sale por 0¢
        bool credit = CreditCardActive; // Credit Card: el primer objeto de la tienda de este turno sale por 0¢
        if (player.coins < price)
        {
            reason = "No tienes suficientes monedas"; return false;
        }

        // Cobrar el precio actual (10, o 5 con Blessing of Steam)
        if (price > 0) PayCoins(player, price);

        // Entregar carta al jugador (tesoro activo o pasivo), siempre cargada
        ResetItemForPlay(card);
        (card.isPassive ? player.passiveItems : player.activeItems).Add(card);

        // Notificar como si se jugara/obtuvo el tesoro para refrescar UIs
        if (pity) _pityUsed = true;
        if (credit) SetCreditCard(false);
        RegisterPurchase();
        OnCardPlayed?.Invoke(player, card);
        OnTreasurePurchased?.Invoke(player, card, slotIndex);
        AddBonusSoulCounter(BonusSoulCondition.TreasureCounters); // Soul of Pride

        // Reemplazar el slot con la cima del mazo
        var replacement = DrawTopTreasure();
        shopRevealed[slotIndex] = replacement;
        OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));

        // Debug.Log($"[GameManager] {player.playerName} compró '{card.cardName}' del slot {slotIndex}. Reemplazado por '{replacement?.cardName ?? "(vacío)"}'");
        return true;
    }

    /// <summary>
    /// Intenta comprar del mazo de tesoros (costo 10). No afecta la tienda revelada.
    /// </summary>
    public bool TryBuyFromTreasureDeck(PlayerData player, out CardData bought, out string reason)
    {
        bought = null; reason = null;
        if (player == null) { reason = "Jugador inválido"; return false; }
        if (!CanPerformAction(player, "Buy")) { reason = _purchasesThisTurn >= MaxPurchasesPerTurn(player) ? "Ya compraste este turno" : "No puedes comprar ahora"; return false; }
        int deckPrice = GetTreasurePrice(player, fromDeck: true);
        if (player.coins < deckPrice) { reason = "No tienes suficientes monedas"; return false; }

        var card = DrawTopTreasure();
        if (card == null) { reason = "No hay cartas en el mazo de tesoros"; return false; }

        if (deckPrice > 0) PayCoins(player, deckPrice);
        // El tesoro no aparece en el tablero hasta que termina la animación de revelado (la rutina reanuda el refresh)
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var buyBoard) && buyBoard != null) buyBoard.SuppressItemRefresh(true);
        (card.isPassive ? player.passiveItems : player.activeItems).Add(card);
        RegisterPurchase();
        OnCardPlayed?.Invoke(player, card);
        OnTreasurePurchased?.Invoke(player, card, -1);
        AddBonusSoulCounter(BonusSoulCondition.TreasureCounters); // Soul of Pride
        AnimateTreasurePurchaseObserved(card, player, -1); // revelado grande en el centro (los clientes lo reproducen al recibir la compra)
        bought = card;
        // Debug.Log($"[GameManager] {player.playerName} compró del mazo '{card.cardName}'");
        return true;
    }

    /// <summary>
    /// Da un tesoro del mazo directamente a un jugador, sin costo (a diferencia de
    /// TryBuyFromTreasureDeck). Usado por efectos como Lazarus' Rags ("gana +1 tesoro").
    /// Reutiliza el mismo camino de eventos (OnCardPlayed/OnTreasurePurchased) que una compra
    /// real, así la animación de vuelo y el mirror a observadores ya existentes cubren esto
    /// sin cambios adicionales.
    /// </summary>
    public CardData GrantTreasureToPlayer(PlayerData player)
    {
        if (player == null) return null;
        var card = DrawTopTreasure();
        if (card == null) return null;
        // Misma animación que comprar la cima del mazo de Tesoros: revelado grande en el centro y vuelo al tablero
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var gainBoard) && gainBoard != null) gainBoard.SuppressItemRefresh(true);
        (card.isPassive ? player.passiveItems : player.activeItems).Add(card);
        OnCardPlayed?.Invoke(player, card);
        OnTreasurePurchased?.Invoke(player, card, -1);
        AddBonusSoulCounter(BonusSoulCondition.TreasureCounters); // Soul of Pride
        AnimateTreasurePurchaseObserved(card, player, -1);
        // Dentro de la cadena: el siguiente eslabón espera a que termine la animación de la carta que llega
        if (Chain.IsResolving) Chain.AddResolutionDelay(3.5f);
        return card;
    }

    /// <summary>
    /// Aumenta el número de slots de tienda hasta un máximo.
    /// Rellena los nuevos slots con cartas del mazo.
    /// </summary>
    public bool ExpandShop(int newSize)
    {
        int target = Mathf.Clamp(newSize, 1, ShopSlotsCap);
        if (target <= shopRevealed.Count) return false;
        int toAdd = target - shopRevealed.Count;
        for (int i = 0; i < toAdd; i++)
        {
            shopRevealed.Add(DrawTopTreasure());
        }
        OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));
        // Debug.Log($"[GameManager] Tienda expandida a {shopRevealed.Count} slots");
        return true;
    }

    private CardData DrawTopTreasure()
    {
        if (treasureDeck.Count == 0)
        {
            // Rebarajar desde descarte si existe
            if (treasureDiscard.Count > 0)
            {
                treasureDeck.AddRange(treasureDiscard);
                treasureDiscard.Clear();
                ShuffleDeck(treasureDeck);
                // Debug.Log("[GameManager] Tesoro: mazo vacío, rebarajado desde descarte");
            }
        }
        if (treasureDeck.Count == 0) return null;
        var top = treasureDeck[treasureDeck.Count - 1];
        treasureDeck.RemoveAt(treasureDeck.Count - 1);
        ResetItemForPlay(top);
        return top;
    }

    /// <summary>Un objeto que sale del mazo entra "nuevo": contadores iniciales de su carta (The Dead Cat vuelve a 9 si se descartó y se recupera).</summary>
    internal static void ResetItemForPlay(CardData c)
    {
        if (c == null) return;
        if (c.copyOriginal != null) c.RevertCopy(); // Modeling Clay destruida: vuelve a ser ella misma
        // Un tesoro que vuelve a salir (usado y destruido antes: Chaos Card) entra cargado; antes conservaba el "gastado"
        // solo en el servidor, y su dueño lo veía descargado mientras los demás lo veían cargado
        c.isReady = !c.entersDeactivated; // Mom's Shovel: entra en juego desactivado
        c.triggerSpent = false;
        if (c.sourceScriptableObject == null) return;
        c.counters = c.sourceScriptableObject.counters;
    }

    #endregion

    private void EnsureAttackBudgetForAllPlayers(int defaultPerTurn = 1)
    {
        if (players == null) return;
        foreach (var p in players)
        {
            if (p == null) continue;
            if (!remainingAttacksByPlayer.ContainsKey(p.playerId))
                remainingAttacksByPlayer[p.playerId] = defaultPerTurn;
        }
    }

    /// <summary>
    /// Reconstruye la mano visual del jugador actual a partir de sus datos (para cartas iniciales)
    /// </summary>
    private void RebuildCurrentPlayerHandUI()
    {
        if (playerHandUI == null || cardPrefab == null)
        {
            Debug.LogWarning("[GameManager] No se puede reconstruir la mano: falta PlayerHandUI o CardPrefab");
            return;
        }

        var player = GetCurrentPlayer();
        if (player == null) return;

        // Limpiar cartas actuales en la UI
        for (int i = playerHandUI.transform.childCount - 1; i >= 0; i--)
        {
            Destroy(playerHandUI.transform.GetChild(i).gameObject);
        }

        // Instanciar cada carta de la mano del jugador
        foreach (var card in player.hand)
        {
            GameObject cardGO = Instantiate(cardPrefab, playerHandUI.transform);
            CardUI cardUI = cardGO.GetComponent<CardUI>();
            if (cardUI != null)
            {
                // Usar sprites directos si están disponibles
                Sprite front = card.frontSprite;
                Sprite back = cardBackSprite != null ? cardBackSprite : card.backSprite;
                cardUI.SetCardData(card, front, back);
            }

            RectTransform rect = cardGO.GetComponent<RectTransform>();
            if (rect != null)
            {
                playerHandUI.AddCardToHand(rect);
            }
        }

        // Debug.Log($"[GameManager] Mano inicial construida: {player.hand.Count} cartas");
    }

    /// <summary>
    /// Da a cada jugador sus cartas y monedas iniciales
    /// </summary>
    private void SetupStartingResources()
    {
        // Debug.Log($"[GameManager] Dando recursos iniciales: {startingHandSize} cartas y {startingCoins} monedas por jugador");
        
        foreach (var player in players)
        {
            // Dar monedas iniciales
            player.coins = startingCoins;
            // Los tableros (PlayerBoardDisplay) ya se vincularon y pintaron sus stats ANTES de
            // este punto (TrySetup corre antes que ContinueGameSetup/SetupStartingResources) —
            // sin este evento, seguían mostrando lo que tuviera player.coins en el momento del
            // bind (en red, la copia de un jugador remoto podía traer un valor viejo de una
            // sesión de Play anterior sin domain reload) hasta el primer ChangePlayerCoins real.
            OnPlayerCoinsChanged?.Invoke(player, player.coins);
            // Debug.Log($"[GameManager] {player.playerName} recibe {startingCoins} monedas iniciales");

            // Robar cartas iniciales (sin animación)
            for (int i = 0; i < startingHandSize; i++)
            {
                CardData card = DrawCard(DeckType.Loot, player);
                if (card != null)
                {
                    // Debug.Log($"[GameManager] {player.playerName} roba carta inicial: {card.cardName}");
                }
                else
                {
                    Debug.LogWarning($"[GameManager] No hay suficientes cartas en el mazo para {player.playerName}");
                    break;
                }
            }
            
            // Debug.Log($"[GameManager] {player.playerName} comienza con {player.hand.Count} cartas y {player.coins}¢");
        }
    }

    /// <summary>
    /// Garantiza que la lista de jugadores exista, tenga al menos uno y con nombres por defecto si faltan
    /// </summary>
    private void EnsurePlayersInitialized()
    {
        if (players == null)
            players = new List<PlayerData>();

        // Si no hay jugadores configurados en el Inspector, crear uno por defecto
        if (players.Count == 0)
        {
            players.Add(new PlayerData(0, "Player 1"));
            // Para multiplayer local, puedes agregar más aquí o configurarlos desde el Inspector
            // players.Add(new PlayerData(1, "Player 2"));
        }

        // Rellenar elementos nulos y nombres vacíos
        for (int i = 0; i < players.Count; i++)
        {
            if (players[i] == null)
            {
                players[i] = new PlayerData(i, $"Player {i + 1}");
                continue;
            }

            if (string.IsNullOrWhiteSpace(players[i].playerName))
            {
                players[i].playerName = $"Player {i + 1}";
            }
        }
    }

    /// <summary>
    /// Crea cartas de prueba para desarrollo
    /// TODO: Reemplazar con ScriptableObjects
    /// </summary>
    private void CreateTestCards()
    {
        // Si hay configuraciones de mazos asignadas, úsalas
        if (lootDeckConfig != null)
        {
            LoadDeckFromConfiguration(lootDeckConfig, ref lootDeck);
            // Debug.Log($"[GameManager] Mazo de Loot cargado desde configuración: {lootDeck.Count} cartas");
        }
        else
        {
            // Fallback: crear cartas de prueba hardcodeadas
            Debug.LogWarning("[GameManager] No hay configuración de mazo de Loot, usando cartas de prueba hardcodeadas");
            for (int i = 0; i < 20; i++)
            {
                CardData card = new CardData(
                    id: i,
                    name: $"Test Card {i + 1}",
                    type: CardType.Loot,
                    spritePath: $"Cards/Front/Loot/card{i % 4}"
                );
                lootDeck.Add(card);
            }
        }

        if (treasureDeckConfig != null)
        {
            LoadDeckFromConfiguration(treasureDeckConfig, ref treasureDeck);
            // Debug.Log($"[GameManager] Mazo de Treasure cargado: {treasureDeck.Count} cartas");
        }

        if (monsterDeckConfig != null)
        {
            LoadDeckFromConfiguration(monsterDeckConfig, ref monsterDeck);
            // Debug.Log($"[GameManager] Mazo de Monster cargado: {monsterDeck.Count} cartas");
        }

        var roomCfg = GetRoomDeckConfig();
        if (roomCfg != null)
        {
            LoadDeckFromConfiguration(roomCfg, ref roomDeck);
        }
        else
        {
            Debug.LogWarning("[GameManager] No hay configuración del mazo de habitaciones (Resources/DeckConfigs/RoomDeckConfig); no habrá habitaciones.");
        }

        // Mezclar los mazos
        ShuffleDeck(lootDeck);
        ShuffleDeck(treasureDeck);
        ShuffleDeck(monsterDeck);
        ShuffleDeck(roomDeck);
        // Habitaciones que no pueden abrir la partida (p.ej. las de dados): se intercambian con la primera permitida
        if (roomDeck.Count > 1 && roomDeck[0].roomNotFirst)
        {
            int ok = roomDeck.FindIndex(c => c != null && !c.roomNotFirst);
            if (ok > 0) { var t = roomDeck[0]; roomDeck[0] = roomDeck[ok]; roomDeck[ok] = t; }
        }
        
        // Debug.Log($"[GameManager] Mazos creados y mezclados");
    }

    /// <summary>
    /// Carga un mazo desde una configuración de DeckConfiguration
    /// </summary>
    private void LoadDeckFromConfiguration(DeckConfiguration config, ref List<CardData> deck)
    {
        if (config == null)
        {
            Debug.LogWarning("[GameManager] Configuración de mazo es null");
            return;
        }

        deck.Clear();
        
        // Obtener todas las cartas expandidas (con duplicados)
        CardDataSO[] expandedCards = config.GetExpandedDeck();
        
        int skippedEternals = 0;
        foreach (var cardSO in expandedCards)
        {
            if (cardSO != null)
            {
                // Evitar que objetos eternos entren al mazo de tesoros del juego
                if (config.deckType == DeckType.Treasure && cardSO.isEternal)
                {
                    skippedEternals++;
                    continue;
                }

                // Convertir CardDataSO a CardData
                CardData cardData = cardSO.ToCardData();
                deck.Add(cardData);
            }
        }
        if (skippedEternals > 0)
        {
            // Debug.Log($"[GameManager] Excluidas {skippedEternals} cartas eternas del mazo de Tesoros ({config.deckName})");
        }
        
        // Debug.Log($"[GameManager] Cargadas {deck.Count} cartas desde {config.deckName}");
    }

    /// <summary>
    /// Mezcla un mazo usando el algoritmo Fisher-Yates
    /// </summary>
    private void ShuffleDeck(List<CardData> deck)
    {
        for (int i = deck.Count - 1; i > 0; i--)
        {
            int randomIndex = UnityEngine.Random.Range(0, i + 1);
            CardData temp = deck[i];
            deck[i] = deck[randomIndex];
            deck[randomIndex] = temp;
        }
    }

    #region Draw Card With Animation

    /// <summary>
    /// Intenta robar una carta con animación (llamado desde Input o UI)
    /// </summary>
    public void TryDrawCardWithAnimation()
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return; // el robo lo hace el servidor (la carta llega por CardDrawnFullClientRpc)
        if (isDrawing)
        {
            // Debug.Log("[GameManager] Ya se está robando una carta, espera...");
            return;
        }

        if (playerHandUI == null || cardPrefab == null)
        {
            Debug.LogError("[GameManager] Falta asignar PlayerHandUI o CardPrefab en el Inspector!");
            return;
        }

        // Validar que sea la fase de robo
        if (currentPhase != GamePhase.Draw)
        {
            Debug.LogWarning($"[GameManager] No puedes robar cartas durante la fase {currentPhase}!");
            return;
        }

    // Robar carta del mazo
        PlayerData currentPlayer = GetCurrentPlayer();
        CardData drawnCard = DrawCard(DeckType.Loot, currentPlayer);

        if (drawnCard == null)
        {
            // Debug.Log("[GameManager] No hay más cartas en el mazo.");
            // Avanzar igualmente a fase de Acción para no atascar el flujo
            ChangePhase(GamePhase.Action);
            return;
        }

    // Pausar timer durante la animación de robo
    PauseTurnTimer();

        // Iniciar animación hacia la mano del jugador actual (o hacia su tablero, si no es
        // el jugador local — ver el chequeo dentro de DrawCardAnimationRoutine).
        StartCoroutine(DrawCardAnimationRoutine(drawnCard, currentPlayer));
        if (!NetworkPrototypeHelper.IsRemoteClient) OnLootDealVisual?.Invoke(currentPlayer); // los demás clientes también ven volar la carta del paso de looteo
        if (!NetworkPrototypeHelper.IsRemoteClient) FireLaserEye(currentPlayer); // Laser Eye!
        // Mom's Purse / Mom's Coin Purse: lootea +N durante el paso de looteo
        int extraLoot = NetworkPrototypeHelper.IsRemoteClient ? 0 : ExtraLootStepDraws(currentPlayer);
        if (extraLoot > 0) StartCoroutine(ExtraLootStepRoutine(currentPlayer, extraLoot));

        // Cambiar a fase de acción después de robar
        ChangePhase(GamePhase.Action);
    }

    /// <summary>
    /// Obtiene la posición en pantalla del contenedor de mano del jugador en el board.
    /// Si no hay board, retorna null para usar el destino legacy.
    /// </summary>
    private Vector2? TryGetPlayerHandScreenPosition(PlayerData player)
    {
        if (player == null || UIRegistry.Instance == null) return null;
        
        if (UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var board) && board != null)
        {
            // Nuevo: soportar Transform world-space (no solo RectTransform)
            var handContainer = board.handFanContainer;
            if (handContainer != null)
            {
                // Si es RectTransform (legacy), usar el método anterior
                var handRT = handContainer as RectTransform;
                if (handRT != null)
                {
                    Camera cam = null;
                    var canvas = handRT.GetComponentInParent<Canvas>();
                    if (canvas != null) cam = canvas.worldCamera;
                    if (cam == null) cam = Camera.main;
                    
                    Vector3 worldPos = handRT.TransformPoint(handRT.rect.center);
                    return UnityEngine.RectTransformUtility.WorldToScreenPoint(cam, worldPos);
                }
                else
                {
                    // World-space Transform: convertir posición del mundo a pantalla
                    Camera cam = Camera.main;
                    if (cam != null)
                    {
                        Vector3 screenPos = cam.WorldToScreenPoint(handContainer.position);
                        return new Vector2(screenPos.x, screenPos.y);
                    }
                }
            }
        }
        
        return null;
    }

    /// <summary>
    /// Igual que TryGetPlayerHandScreenPosition pero devuelve una posición world-space
    /// compatible con Camera.main.ScreenToWorldPoint (mismo criterio que usa
    /// AnimateItemToDiscardRoutine para calcular el destino). No usar handFanContainer.position
    /// directamente como world pos: si el contenedor vive en un Canvas, esa posición no es
    /// interpretable por ScreenToWorldPoint y el vuelo termina en un punto sin relación real.
    /// </summary>
    internal Vector3? TryGetPlayerHandWorldPosition(PlayerData player)
    {
        var screenPos = TryGetPlayerHandScreenPosition(player);
        if (!screenPos.HasValue || Camera.main == null) return null;
        Vector3 worldPos = Camera.main.ScreenToWorldPoint(new Vector3(screenPos.Value.x, screenPos.Value.y, 10f));
        worldPos.z = 0f;
        return worldPos;
    }

    private Transform _lootDeckObject;

    /// <summary>Posición en pantalla del mazo de Loot (null si no se encuentra).</summary>
    private Vector2? TryGetLootDeckScreenPosition()
    {
        if (_lootDeckObject == null)
        {
            var go = GameObject.Find("MazoLoot");
            if (go != null) _lootDeckObject = go.transform;
        }
        if (_lootDeckObject == null) return null;
        Vector3 world = _lootDeckObject.position;
        var r = _lootDeckObject.GetComponentInChildren<Renderer>();
        if (r != null) world = r.bounds.center;
        else
        {
            var rt = _lootDeckObject as RectTransform;
            if (rt != null) world = rt.TransformPoint(rt.rect.center);
        }
        return WorldToScreenPoint(world);
    }

    /// <summary>Posición local (en la capa de animación) desde donde sale una carta de Loot: el mazo de Loot, o el centro si no se halla.</summary>
    private Vector2 LootDeckStartLocalPos(RectTransform layer)
    {
        var screen = TryGetLootDeckScreenPosition();
        if (screen.HasValue && layer != null)
        {
            var canvas = layer.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen.Value, cam, out var local)) return local;
        }
        return Vector2.zero;
    }

    // Compost: el próximo vuelo de Loot sale de la cima del DESCARTE (boca arriba), no del mazo
    private readonly Queue<KeyValuePair<CardData, float>> _lootFlightFromDiscard = new Queue<KeyValuePair<CardData, float>>();
    internal void QueueLootFlightFromDiscard(CardData card) { if (card != null) _lootFlightFromDiscard.Enqueue(new KeyValuePair<CardData, float>(card, GameClock.Now)); }

    private void ApplyLootFlightOrigin(RectTransform layer, RectTransform rt, Image img)
    {
        // Un aviso viejo (en esta pantalla no hubo vuelo para ese looteo) no debe desviar vuelos posteriores
        while (_lootFlightFromDiscard.Count > 0 && GameClock.Now - _lootFlightFromDiscard.Peek().Value > 3f) _lootFlightFromDiscard.Dequeue();
        if (_lootFlightFromDiscard.Count == 0 || layer == null || rt == null) return;
        var card = _lootFlightFromDiscard.Dequeue().Key;
        var screen = TryGetDiscardPileScreenCenter(CardType.Loot);
        if (screen.HasValue)
        {
            var canvas = layer.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen.Value, cam, out var local)) rt.anchoredPosition = local;
        }
        if (img != null && card != null && !string.IsNullOrEmpty(card.frontSpritePath))
        {
            var front = card.frontSprite != null ? card.frontSprite : Resources.Load<Sprite>(card.frontSpritePath);
            if (front != null)
            {
                img.sprite = front; // la carta del descarte es pública: vuela boca arriba (en todas las pantallas)
                img.preserveAspect = true;
                // El frente tiene otra proporción que el dorso: mismo alto, ancho según su sprite (si no, salía estirado)
                float aspect = front.rect.width / Mathf.Max(1f, front.rect.height);
                rt.sizeDelta = new Vector2(rt.sizeDelta.y * aspect, rt.sizeDelta.y);
            }
        }
    }

    /// <summary>Solo visual: una carta de Loot (dorso) vuela del mazo al tablero de 'target'. No toca manos ni 'isDrawing' (se puede repartir a varios a la vez).</summary>
    internal void FlyLootCardVisual(PlayerData target)
    {
        if (target == null || cardBackSprite == null) return;
        StartCoroutine(FlyLootCardVisualRoutine(target));
    }

    // Cartas de Loot que están volando hacia la mano de un jugador: el abanico del tablero no las cuenta hasta que aterrizan.
    private readonly Dictionary<int, int> _lootInFlight = new Dictionary<int, int>();
    public int LootInFlightTo(int playerId) => _lootInFlight.TryGetValue(playerId, out var n) ? n : 0;
    private void BeginLootFlight(PlayerData p) { if (p != null) _lootInFlight[p.playerId] = LootInFlightTo(p.playerId) + 1; }
    private void EndLootFlight(PlayerData p)
    {
        if (p == null) return;
        _lootInFlight[p.playerId] = Mathf.Max(0, LootInFlightTo(p.playerId) - 1);
        OnHandCountChanged?.Invoke(p); // el abanico del tablero ya puede mostrar la carta que aterrizó
    }

    private IEnumerator FlyLootCardVisualRoutine(PlayerData target)
    {
        RectTransform layer = animationLayer;
        if (layer == null && playerHandUI != null)
        {
            var canvas = playerHandUI.GetComponentInParent<Canvas>();
            if (canvas != null) layer = canvas.transform as RectTransform;
        }
        var handScreen = TryGetPlayerHandScreenPosition(target);
        if (layer == null || !handScreen.HasValue) yield break;
        BeginLootFlight(target);
        Vector2 size = animCardSize;
        var prefabRect = cardPrefab != null ? cardPrefab.GetComponent<RectTransform>() : null;
        if (usePrefabSizeForAnim && prefabRect != null && prefabRect.sizeDelta != Vector2.zero) size = prefabRect.sizeDelta * prefabSizeAnimScale;

        var temp = new GameObject("DealAnimCard", typeof(RectTransform), typeof(Image));
        var rt = temp.GetComponent<RectTransform>();
        rt.SetParent(layer, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = LootDeckStartLocalPos(layer);
        var img = temp.GetComponent<Image>();
        img.sprite = cardBackSprite;
        img.raycastTarget = false;
        ApplyLootFlightOrigin(layer, rt, img);

        var cv = layer.GetComponentInParent<Canvas>();
        Camera cam = cv != null && cv.renderMode != RenderMode.ScreenSpaceOverlay ? cv.worldCamera : null;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, handScreen.Value, cam, out var dest))
            yield return rt.DOAnchorPos(dest, slideDuration).SetEase(slideEase).SetLink(temp).WaitForCompletion();
        Destroy(temp);
        EndLootFlight(target);
    }

    /// <summary>
    /// Animación de robo de carta desde el centro de la mesa hacia la mano del jugador
    /// </summary>
    private IEnumerator DrawCardAnimationRoutine(CardData cardData, PlayerData targetPlayer = null)
    {
        isDrawing = true;
        _drawingSince = GameClock.Now;
        
        // Si no se especifica jugador, usar el actual
        if (targetPlayer == null)
            targetPlayer = GetCurrentPlayer();

        // Asegurar capa de animación
        RectTransform layer = animationLayer;
        if (layer == null)
        {
            Canvas canvas = playerHandUI.GetComponentInParent<Canvas>();
            if (canvas != null)
                layer = canvas.transform as RectTransform;
        }
        if (layer == null)
        {
            Debug.LogWarning("[GameManager] No se encontró una capa para animación (Canvas).");
            isDrawing = false;
            // Asegurar reanudar el temporizador en caso de fallo temprano
            ResumeTurnTimer();
            yield break;
        }

        BeginLootFlight(targetPlayer);
        // Determinar tamaño de carta para la animación
        Vector2 size = animCardSize;
        RectTransform prefabRect = cardPrefab.GetComponent<RectTransform>();
        if (usePrefabSizeForAnim && prefabRect != null && prefabRect.sizeDelta != Vector2.zero)
        {
            size = prefabRect.sizeDelta * prefabSizeAnimScale;
        }

        // Crear objeto temporal para animación
        GameObject temp = new GameObject("DrawAnimCard", typeof(RectTransform), typeof(Image));
        RectTransform tempRect = temp.GetComponent<RectTransform>();
        tempRect.SetParent(layer, worldPositionStays: false);
        tempRect.anchorMin = new Vector2(0.5f, 0.5f);
        tempRect.anchorMax = new Vector2(0.5f, 0.5f);
        tempRect.pivot = new Vector2(0.5f, 0.5f);
        tempRect.sizeDelta = size;
        tempRect.anchoredPosition = LootDeckStartLocalPos(layer); // sale del mazo de Loot

        Image tempImg = temp.GetComponent<Image>();
        tempImg.sprite = cardBackSprite;
        tempImg.raycastTarget = false;
        ApplyLootFlightOrigin(layer, tempRect, tempImg);

        // Intentar obtener la posición de la mano del jugador en el board
        Vector2? handScreenPos = TryGetPlayerHandScreenPosition(targetPlayer);
        Vector2 targetLocalPos;
        
        if (handScreenPos.HasValue)
        {
            // Convertir posición de pantalla a local del layer de animación
            var canvas = layer.GetComponentInParent<Canvas>();
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, handScreenPos.Value, canvas?.worldCamera, out targetLocalPos))
            {
                // Animar hacia la posición de la mano en el board
                yield return tempRect.DOAnchorPos(targetLocalPos, slideDuration).SetEase(slideEase).WaitForCompletion();
            }
            else
            {
                // Fallback: fuera de cámara por abajo
                float targetY = -(layer.rect.height * 0.5f + size.y);
                yield return tempRect.DOAnchorPosY(targetY, slideDuration).SetEase(slideEase).WaitForCompletion();
            }
        }
        else
        {
            // Fallback: fuera de cámara por abajo (comportamiento original para HUD legacy)
            float targetY = -(layer.rect.height * 0.5f + size.y);
            yield return tempRect.DOAnchorPosY(targetY, slideDuration).SetEase(slideEase).WaitForCompletion();
        }

        Destroy(temp);
        EndLootFlight(targetPlayer);

        // playerHandUI es un único elemento visual en esta pantalla, vinculado siempre al
        // jugador LOCAL (ver NetworkGameBridge.ApplyLocalPerspective/RebuildHandUIForPlayer).
        // La animación de vuelo de arriba ya apuntó correctamente al tablero de
        // targetPlayer sea quien sea; pero insertar la carta real en playerHandUI solo
        // corresponde si targetPlayer es realmente el jugador local — si no, sería
        // visualmente incorrecto mostrar la carta de otro jugador en mi propia mano. El
        // conteo/abanico del tablero de targetPlayer ya se refresca solo (OnCardDrawn /
        // OnHandCountChanged → PlayerBoardDisplay.RefreshHandFan).
        bool isMyOwnHand = true;
        if (NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.LocalPlayerIndex >= 0)
        {
            isMyOwnHand = targetPlayer != null && targetPlayer.playerId == NetworkGameBridge.Instance.LocalPlayerIndex;
        }

        if (!isMyOwnHand)
        {
            isDrawing = false;
            ResumeTurnTimer();
            if (turnTimerPauseCount > 0) ResetTurnTimerPause();
            yield break;
        }

        // Obtener sprite frontal: primero intentar Resources path, si no usar referencia directa
        Sprite cardFrontSprite = null;
        if (!string.IsNullOrEmpty(cardData.frontSpritePath))
        {
            cardFrontSprite = Resources.Load<Sprite>(cardData.frontSpritePath);
            if (cardFrontSprite == null)
            {
                Debug.LogWarning($"[GameManager] No se pudo cargar sprite desde path: '{cardData.frontSpritePath}'. Usando referencia directa si existe.");
            }
        }
        if (cardFrontSprite == null && cardData.frontSprite != null)
        {
            cardFrontSprite = cardData.frontSprite;
        }

        // Instanciar la carta real en la mano del jugador
        GameObject cardGO = Instantiate(cardPrefab, playerHandUI.transform);

        // Configurar la carta con CardData
        CardUI cardUI = cardGO.GetComponent<CardUI>();
        if (cardUI != null)
        {
            cardUI.SetCardData(cardData, cardFrontSprite, cardBackSprite);
        }
        else
        {
            Debug.LogWarning("[GameManager] El prefab no tiene componente CardUI!");
        }

        // Añadir a la mano con animación
        RectTransform newCardRect = cardGO.GetComponent<RectTransform>();
        if (newCardRect != null)
        {
            // efecto de aparición sutil
            Vector3 originalScale = newCardRect.localScale;
            newCardRect.localScale = originalScale * appearScale;

            playerHandUI.AddCardToHand(newCardRect);

            // pequeño pop-in
            newCardRect.DOScale(originalScale, appearDuration).SetEase(Ease.OutQuad);
        }

        isDrawing = false;
        // Reanudar timer tras terminar animación de robo
        ResumeTurnTimer();
        // Seguridad: limpiar pausas anidadas si alguna quedó colgada
        if (turnTimerPauseCount > 0) ResetTurnTimerPause();
    }

    /// <summary>
    /// Añade visualmente una carta a la mano del jugador actual (sin animación de robo completa).
    /// Útil para recompensas (loot/treasure) fuera de la fase de Draw.
    /// </summary>
    public void AddCardToCurrentHandUI(CardData cardData)
    {
        if (playerHandUI == null || cardPrefab == null || cardData == null)
        {
            Debug.LogWarning("[GameManager] No se pudo agregar carta a la mano (falta PlayerHandUI/CardPrefab o cardData null)");
            return;
        }

        // Obtener sprite frontal: intentar por path primero, luego referencia directa
        Sprite cardFrontSprite = null;
        if (!string.IsNullOrEmpty(cardData.frontSpritePath))
        {
            cardFrontSprite = Resources.Load<Sprite>(cardData.frontSpritePath);
            if (cardFrontSprite == null && cardData.frontSprite != null)
            {
                cardFrontSprite = cardData.frontSprite;
            }
        }
        else if (cardData.frontSprite != null)
        {
            cardFrontSprite = cardData.frontSprite;
        }

        // Instanciar carta en la mano
        GameObject cardGO = Instantiate(cardPrefab, playerHandUI.transform);
        CardUI cardUI = cardGO.GetComponent<CardUI>();
        if (cardUI != null)
        {
            cardUI.SetCardData(cardData, cardFrontSprite, cardBackSprite);
        }
        else
        {
            Debug.LogWarning("[GameManager] El prefab no tiene componente CardUI!");
        }

        // Añadir con pequeño pop
        RectTransform rect = cardGO.GetComponent<RectTransform>();
        if (rect != null)
        {
            Vector3 original = rect.localScale;
            rect.localScale = original * appearScale;
            playerHandUI.AddCardToHand(rect);
            rect.DOScale(original, appearDuration).SetEase(Ease.OutQuad);
        }
    }

    /// <summary>
    /// Anima una carta desde una posición de pantalla hasta la pila de descarte correspondiente a su tipo.
    /// Usado cuando un jugador usa una carta de Loot (vuela al descarte con su sprite frontal).
    /// </summary>
    public void AnimateCardToDiscard(CardData card, Vector2 startScreenPos)
    {
        if (card == null) return;
        StartCoroutine(TrackCardFlight(AnimateCardToDiscardRoutine(card, startScreenPos)));
    }

    // Vuelos de cartas (mano -> descarte) en curso: ResolveLootLink los usa para saber si alguien
    // todavía va a reanudar la animación de monedas que espera al descarte.
    private int _cardFlightsInProgress = 0;
    private IEnumerator TrackCardFlight(IEnumerator inner)
    {
        _cardFlightsInProgress++;
        try { yield return StartCoroutine(inner); }
        finally { _cardFlightsInProgress = Mathf.Max(0, _cardFlightsInProgress - 1); }
    }

    /// <summary>
    /// Anima un tesoro desde su posición world-space en el tablero del jugador hasta la pila de descarte.
    /// Usado cuando el jugador descarta un tesoro por muerte o efectos.
    /// </summary>
    public void AnimateItemToDiscard(CardData item, PlayerData owner, Vector3? startWorldPos = null, float? scaleOverride = null)
    {
        if (item == null || owner == null) return;
        StartCoroutine(AnimateItemToDiscardRoutine(item, owner, startWorldPos, scaleOverride));
    }

    /// <summary>
    /// Notificación ligera para que los DEMÁS jugadores (no el comprador) vean que alguien
    /// compró un tesoro: vuela desde el centro de pantalla (zona de la tienda) hasta el
    /// itemsContainer del comprador, que es donde el tesoro realmente termina. A diferencia
    /// de AnimateItemToDiscard, el destino NO es una pila de descarte — un tesoro comprado no
    /// se descarta, se queda en el tablero del comprador.
    /// </summary>
    /// <summary>
    /// shopSlotIndex: el mismo valor que reporta OnTreasurePurchased — el índice del slot de la
    /// tienda revelada del que se compró, o -1 si se compró a ciegas del mazo de tesoros. Se usa
    /// para que el vuelo salga del lugar real (el slot de la tienda, o el mazo de tesoros) en vez
    /// de un origen genérico.
    /// </summary>
    public void AnimateTreasurePurchaseObserved(CardData item, PlayerData buyer, int shopSlotIndex)
    {
        if (item == null || buyer == null) return;
        StartCoroutine(AnimateTreasurePurchaseObservedRoutine(item, buyer, shopSlotIndex));
    }

    private IEnumerator AnimateTreasurePurchaseObservedRoutine(CardData item, PlayerData buyer, int shopSlotIndex)
    {
        // Network_MirrorTreasurePurchased ya suprimió el refresh de items de este jugador ANTES
        // de llamar acá (para que RefreshItems no pinte el tesoro antes de que el vuelo llegue).
        // Esta rutina es la única responsable de reanudarlo — CUALQUIER salida temprana de acá
        // en adelante (board no encontrado, sin cámara, etc.) tiene que pasar por este mismo
        // camino de limpieza, o el tablero de este jugador queda con los items congelados para
        // siempre.
        if (UIRegistry.Instance == null || !UIRegistry.Instance.TryGetPlayerBoard(buyer.playerId, out var board) || board == null || board.itemsContainer == null)
        {
            if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(buyer.playerId, out var fallbackBoard) && fallbackBoard != null)
            {
                fallbackBoard.SuppressItemRefresh(false);
                fallbackBoard.ForceRefreshItems();
            }
            yield break;
        }
        if (Camera.main == null)
        {
            board.SuppressItemRefresh(false);
            board.ForceRefreshItems();
            yield break;
        }

        if (shopSlotIndex == -1)
        {
            yield return TreasureRevealRoutine(item, board);
            yield break;
        }

        GameObject temp = new GameObject("TreasurePurchaseAnim");
        SpriteRenderer sr = temp.AddComponent<SpriteRenderer>();
        Sprite itemSprite = item.frontSprite;
        if (itemSprite == null && !string.IsNullOrEmpty(item.frontSpritePath))
        {
            itemSprite = Resources.Load<Sprite>(item.frontSpritePath);
        }
        sr.sprite = itemSprite;
        sr.sortingLayerName = "Default";
        sr.sortingOrder = 1000;

        // Origen real: el slot de la tienda comprado, o el mazo de tesoros si se compró a
        // ciegas (shopSlotIndex < 0) — antes siempre salía del centro de pantalla, dando la
        // impresión de que el tesoro venía de cualquier lado (p.ej. del mazo de Loot, que suele
        // estar cerca del centro del tablero).
        Vector3? startWorldPos = null;
        if (shopSlotIndex >= 0 && TreasureShopManager.Instance != null)
        {
            var shopSlots = TreasureShopManager.Instance.GetComponentsInChildren<TreasureSlot>();
            if (shopSlotIndex < shopSlots.Length && shopSlots[shopSlotIndex] != null)
            {
                startWorldPos = shopSlots[shopSlotIndex].transform.position;
            }
        }
        else
        {
            var deckUI = FindFirstObjectByType<TreasureDeckUI>();
            if (deckUI != null) startWorldPos = deckUI.transform.position;
        }

        Vector3 startPos;
        if (startWorldPos.HasValue)
        {
            startPos = startWorldPos.Value;
        }
        else
        {
            startPos = Camera.main.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 10f));
            startPos.z = 0f;
        }
        temp.transform.position = startPos;
        temp.transform.localScale = Vector3.one * 0.3f;

        Vector3 targetPos = board.itemsContainer.position;
        Vector3 midPoint = (startPos + targetPos) * 0.5f;
        midPoint.y += 2f;
        Vector3[] path = new Vector3[] { startPos, midPoint, targetPos };

        yield return temp.transform.DOPath(path, slideDuration, PathType.CatmullRom, PathMode.Full3D)
            .SetEase(slideEase)
            .WaitForCompletion();

        Destroy(temp);
        board.SuppressItemRefresh(false);
        board.ForceRefreshItems();
    }

    /// <summary>
    /// Compra de la cima del mazo de Tesoros: carta grande (dorso) en el centro, tiembla, brilla, se da vuelta mostrando el tesoro
    /// y vuela al tablero del comprador. Lo ven todos los jugadores. Al terminar reanuda el refresh de objetos del tablero.
    /// </summary>
    /// <summary>true mientras se ve el revelado de un tesoro comprado: la UI de pantalla (botones de habitación...) se oculta.</summary>
    public static bool TreasureRevealActive => s_treasureRevealCount > 0;
    private static int s_treasureRevealCount;

    /// <summary>Al salir de una partida (volver al menú / jugar otra vez): contadores estáticos a cero.</summary>
    public static void ResetStaticsForNewGame()
    {
        s_treasureRevealCount = 0;
        s_lootDealCount = 0;
    }

    private class RevealRequest { public CardData item; public PlayerBoardDisplay board; public bool done; }
    private readonly List<RevealRequest> _revealQueue = new List<RevealRequest>();
    private bool _revealRunnerActive;
    private float _lastRevealQueuedAt;
    internal const int MaxRevealsAtOnce = 5;

    /// <summary>
    /// Revelado de un tesoro ganado. Pasa por una fila: los que llegan juntos (re-rolear varios objetos, varios tesoros de golpe)
    /// se revelan a la vez, uno al lado del otro, hasta 5; los demás salen en el siguiente grupo, cuando termina el anterior.
    /// Así es igual en el servidor y en los clientes (a cada uno le llegan los tesoros por separado).
    /// </summary>
    private IEnumerator TreasureRevealRoutine(CardData item, PlayerBoardDisplay board)
    {
        s_treasureRevealCount++;
        var req = new RevealRequest { item = item, board = board };
        if (board != null) board.MarkItemArriving(item, true); // en el tablero no se ve hasta que llega su carta
        if (item != null) s_itemsArriving.Add(item); // sus efectos sobre los monstruos (Soy Milk) se ven cuando llega
        try
        {
            _revealQueue.Add(req);
            _lastRevealQueuedAt = Time.unscaledTime;
            if (!_revealRunnerActive) StartCoroutine(RevealQueueRunner());
            while (!req.done) yield return null;
        }
        finally
        {
            s_treasureRevealCount = Mathf.Max(0, s_treasureRevealCount - 1);
            if (board != null) board.MarkItemArriving(item, false);
            if (item != null) s_itemsArriving.Remove(item);
        }
    }

    private IEnumerator RevealQueueRunner()
    {
        _revealRunnerActive = true;
        try
        {
            while (_revealQueue.Count > 0)
            {
                // Junta los que llegan seguidos: espera hasta que pasen 0,35 s sin que llegue otro (máx. 1,5 s) o haya 5
                float gather = 0f;
                while (_revealQueue.Count < MaxRevealsAtOnce && Time.unscaledTime - _lastRevealQueuedAt < 0.35f && gather < 1.5f)
                { gather += Time.unscaledDeltaTime; yield return null; }
                // Si se están repartiendo cartas de Loot (recompensa de lootear), el tesoro se revela cuando terminan
                float lw = 0f;
                while (LootDealActive && lw < 6f) { lw += GameClock.DeltaTime; yield return null; }
                int n = Mathf.Min(MaxRevealsAtOnce, _revealQueue.Count);
                var batch = _revealQueue.GetRange(0, n);
                _revealQueue.RemoveRange(0, n);
                int running = n;
                for (int i = 0; i < n; i++)
                {
                    var r = batch[i];
                    StartCoroutine(RunReveal(r, i, n, () => running--));
                }
                while (running > 0) yield return null;
            }
        }
        finally { _revealRunnerActive = false; }
    }

    private IEnumerator RunReveal(RevealRequest r, int slot, int count, Action onEnd)
    {
        try
        {
            if (r.board != null && r.item != null && Camera.main != null) yield return TreasureRevealInner(r.item, r.board, slot, count);
            else if (r.board != null) { r.board.MarkItemArriving(r.item, false); r.board.SuppressItemRefresh(false); r.board.ForceRefreshItems(); }
        }
        finally { if (r.board != null) r.board.MarkItemArriving(r.item, false); r.done = true; onEnd?.Invoke(); }
    }

    private IEnumerator TreasureRevealInner(CardData item, PlayerBoardDisplay board, int slot = 0, int count = 1)
    {
        var cam = Camera.main;
        Sprite front = item.frontSprite;
        if (front == null && !string.IsNullOrEmpty(item.frontSpritePath)) front = Resources.Load<Sprite>(item.frontSpritePath);
        Sprite back = Resources.Load<Sprite>("Cards/Back/Treasure_Back");
        if (back == null) back = front;
        if (front == null) front = back;

        Vector3 center = cam.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 10f));
        center.z = 0f;
        float targetH = cam.orthographic ? cam.orthographicSize * 2f * 0.55f : 5.5f; // ~55% del alto de la pantalla
        bool lead = slot == 0; // en un grupo, solo la primera pone el fondo oscuro y los sonidos
        if (count > 1)
        {
            // Varias a la vez: más chicas y en fila, centradas
            float viewW = cam.orthographic ? cam.orthographicSize * 2f * cam.aspect : 18f;
            float maxByWidth = viewW * 0.9f / (count * 1.1f) / 0.72f; // alto que entra a lo ancho (carta ~0.72 de ancho/alto)
            targetH = Mathf.Min(targetH * (count <= 3 ? 0.75f : 0.6f), maxByWidth);
            float spacing = targetH * 0.72f * 1.12f;
            center.x += (slot - (count - 1) * 0.5f) * spacing;
        }
        // Cada sprite tiene su propio tamaño (píxeles por unidad distintos): la escala se calcula por sprite para que el frente no salga gigante
        float ScaleFor(Sprite sp) => sp != null && sp.bounds.size.y > 0.001f ? targetH / sp.bounds.size.y : 1f;
        float backScale = ScaleFor(back), frontScale = ScaleFor(front);
        Vector2 cardSize = back != null ? (Vector2)back.bounds.size * backScale : new Vector2(targetH * 0.72f, targetH);

        var root = new GameObject("TreasureRevealAnim");
        root.transform.position = center;
        // Capa de orden más alta: por encima de todas las cartas del tablero
        var layers = SortingLayer.layers;
        int topLayer = layers != null && layers.Length > 0 ? layers[layers.Length - 1].id : 0;

        // Fondo oscuro sobre toda la mesa
        var dimGO = new GameObject("Dim");
        dimGO.transform.position = new Vector3(center.x, center.y, 0f);
        var dim = dimGO.AddComponent<SpriteRenderer>();
        dim.sprite = PlainWhiteSprite();
        dim.sortingLayerID = topLayer;
        dim.sortingOrder = 2990;
        dim.color = new Color(0f, 0f, 0f, 0f);
        float viewH = cam.orthographic ? cam.orthographicSize * 2f : 20f;
        { var sc = cam.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 10f)); dimGO.transform.position = new Vector3(sc.x, sc.y, 0f); } // el fondo siempre centrado en pantalla
        dimGO.transform.localScale = new Vector3(viewH * cam.aspect * 1.2f, viewH * 1.2f, 1f);
        if (lead) dim.DOFade(0.65f, 0.35f);

        // Resplandor dorado suave detrás de la carta (sin bordes)
        var glow = RevealFx.CreateGlow(root.transform, cardSize, new Color(1f, 0.82f, 0.3f), 2998);
        var glowGO = glow.gameObject;
        Vector3 glowBase = glowGO.transform.localScale;

        var cardGO = new GameObject("Card");
        cardGO.transform.SetParent(root.transform, false);
        var sr = cardGO.AddComponent<SpriteRenderer>();
        sr.sprite = back;
        sr.sortingOrder = 3000;
        cardGO.transform.localScale = Vector3.one * backScale;

        // Capa blanca con la silueta de la carta: se va "encendiendo" hasta quedar blanca
        var white = RevealFx.CreateWhiteOut(root.transform, back, backScale, cardSize, 3001);

        // Partículas: chispas que salen de la carta, cada vez más
        var sparks = CreateRevealSparks(root.transform, cardSize);

        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.sortingLayerID = topLayer;
        root.transform.localScale = Vector3.zero;
        // 1) Aparece
        yield return root.transform.DOScale(1f, 0.35f).SetEase(Ease.OutBack).WaitForCompletion();
        yield return new WaitForSeconds(0.2f);

        // 2) Tiembla, brilla y se vuelve blanca. Sonido: el comienzo de "power up 4" como subida (igual que las almas globales)
        var buildup = lead ? AudioManager.PlayHandle("power up 4") : default;
        var em = sparks.emission;
        em.rateOverTime = 8f;
        float rate = 8f;
        DOTween.To(() => rate, v => { rate = v; if (sparks != null) { var e2 = sparks.emission; e2.rateOverTime = v; } }, 90f, 1.3f).SetEase(Ease.InQuad);
        glow.DOFade(0.85f, 1.3f).SetEase(Ease.InQuad);
        glowGO.transform.DOScale(glowBase * 1.2f, 1.3f).SetEase(Ease.InQuad);
        white.DOFade(0.95f, 1.3f).SetEase(Ease.InQuad);
        yield return AcceleratingTremble(root.transform, 1.3f, cardSize.x * 0.035f, 8f).WaitForCompletion(); // temblor que empieza lento y se acelera
        root.transform.localRotation = Quaternion.identity;
        if (lead) { AudioManager.StopHandle(buildup, 0.12f); AudioManager.Play("choir", 0.9f, 0f, 0.2f); }

        // 3) Se da vuelta: se cierra de lado, cambia al frente (estallido de chispas) y se abre ya revelada
        yield return root.transform.DOScaleX(0f, 0.12f).SetEase(Ease.InQuad).WaitForCompletion();
        sr.sprite = front;
        cardGO.transform.localScale = Vector3.one * frontScale;
        Vector2 frontSize = front != null ? (Vector2)front.bounds.size * frontScale : cardSize;
        RevealFx.SetWhiteOutSprite(white, front, frontScale, frontSize);
        em.rateOverTime = 0f;
        sparks.Emit(70);
        yield return root.transform.DOScaleX(1f, 0.12f).SetEase(Ease.OutQuad).WaitForCompletion();
        white.DOFade(0f, 0.45f);
        // Queda brillando detrás, latiendo, como la carta del ganador
        glowGO.transform.DOKill();
        glowGO.transform.localScale = glowBase;
        glow.DOFade(0.6f, 0.6f);
        RevealFx.Pulse(glow);
        root.transform.DOPunchScale(Vector3.one * 0.08f, 0.3f, 6, 0.6f);
        root.transform.DOShakePosition(0.35f, new Vector3(cardSize.x * 0.03f, cardSize.y * 0.02f, 0f), 28, 90f, false, true); // pequeño temblor al revelarse
        yield return new WaitForSeconds(1.4f); // se lee qué tesoro salió

        // 4) Vuela al tablero del comprador, achicándose al tamaño de los objetos del tablero (el fondo se aclara)
        dim.DOFade(0f, 0.5f);
        glow.DOKill();
        glow.DOFade(0f, 0.4f);
        Vector3 targetPos = board.GetItemWorldPosition(item); // cada carta a SU lugar (antes todas iban al último espacio)
        float itemH = 0f;
        if (board.itemsContainer != null)
            foreach (var r in board.itemsContainer.GetComponentsInChildren<SpriteRenderer>())
                if (r != null && r.sprite != null && r.gameObject.activeInHierarchy) { itemH = r.bounds.size.y; break; }
        float endScale = itemH > 0.01f ? itemH / Mathf.Max(0.01f, frontSize.y) : 0.25f;
        Vector3 mid = (center + targetPos) * 0.5f; mid.y += 2f;
        var seq = DOTween.Sequence();
        seq.Append(root.transform.DOPath(new[] { center, mid, targetPos }, 0.7f, PathType.CatmullRom, PathMode.Full3D).SetEase(Ease.InOutQuad));
        seq.Join(root.transform.DOScale(endScale, 0.7f).SetEase(Ease.InQuad));
        yield return seq.WaitForCompletion();

        Destroy(root);
        Destroy(dimGO);
        board.MarkItemArriving(item, false);
        board.SuppressItemRefresh(false);
        board.ForceRefreshItems();
    }

    /// <summary>
    /// Temblor que empieza lento y se va acelerando (y un poco más fuerte) hasta el final; al terminar la carta queda en su
    /// posición y rotación originales. posAmp = desplazamiento máximo (mundo), rotAmp = grados máximos.
    /// </summary>
    internal static Tween AcceleratingTremble(Transform t, float duration, float posAmp, float rotAmp)
    {
        Vector3 basePos = t.position;
        Quaternion baseRot = t.localRotation;
        const float f0 = 2.5f, f1 = 16f; // vibraciones por segundo al inicio / al final
        return DOVirtual.Float(0f, 1f, duration, k =>
        {
            if (t == null) return;
            float time = k * duration;
            float phase = 2f * Mathf.PI * (f0 * time + (f1 - f0) * time * time / (2f * duration)); // frecuencia creciente
            float amp = Mathf.Lerp(0.45f, 1f, k);
            t.position = basePos + new Vector3(Mathf.Sin(phase) * posAmp * amp, Mathf.Sin(phase * 1.31f + 1.2f) * posAmp * 0.6f * amp, 0f);
            t.localRotation = baseRot * Quaternion.Euler(0f, 0f, Mathf.Sin(phase * 0.87f + 0.5f) * rotAmp * amp);
        }).SetEase(Ease.Linear).OnComplete(() => { if (t != null) { t.position = basePos; t.localRotation = baseRot; } })
          .OnKill(() => { if (t != null) { t.position = basePos; t.localRotation = baseRot; } });
    }

    private static Sprite s_plainWhite;
    private static Sprite PlainWhiteSprite()
    {
        if (s_plainWhite != null) return s_plainWhite;
        var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        var px = new Color32[16]; for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
        t.SetPixels32(px); t.Apply();
        s_plainWhite = Sprite.Create(t, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f); // 1x1 unidad
        return s_plainWhite;
    }

    private static Texture2D s_sparkTex;
    /// <summary>Sistema de partículas creado por código: chispas doradas/blancas que salen del borde de la carta.</summary>
    private static ParticleSystem CreateRevealSparks(Transform parent, Vector2 cardSize)
    {
        var go = new GameObject("Sparks");
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 5f;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.2f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.5f, 1f), new Color(1f, 1f, 1f, 1f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 400;
        main.gravityModifier = -0.15f; // suben un poco
        var em = ps.emission;
        em.rateOverTime = 0f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Rectangle;
        shape.scale = new Vector3(cardSize.x, cardSize.y, 1f);
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.85f, 0.4f), 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
        var rend = go.GetComponent<ParticleSystemRenderer>();
        if (s_sparkTex == null)
        {
            // chispa redonda suave
            const int n = 32;
            s_sparkTex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n * 0.5f, n * 0.5f)) / (n * 0.5f);
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Pow(Mathf.Clamp01(1f - d), 1.6f) * 255f), 0, 255);
                px[y * n + x] = new Color32(255, 255, 255, a);
            }
            s_sparkTex.SetPixels32(px); s_sparkTex.Apply();
        }
        var shader = Shader.Find("Sprites/Default");
        if (shader != null) { var mat = new Material(shader); mat.mainTexture = s_sparkTex; rend.sharedMaterial = mat; }
        rend.sortingOrder = 3002;
        ps.Play();
        return ps;
    }

    /// <summary>
    /// Obtiene la posición world-space de un item en el tablero ANTES de eliminarlo de las listas del jugador
    /// </summary>
    private Vector3 GetItemWorldPositionBeforeRemoval(PlayerBoardDisplay board, CardData item)
    {
        if (board == null || board.itemsContainer == null || item == null)
            return Vector3.zero;

        Sprite itemSprite = item.frontSprite;
        if (itemSprite == null && !string.IsNullOrEmpty(item.frontSpritePath))
        {
            itemSprite = Resources.Load<Sprite>(item.frontSpritePath);
        }

        // Buscar el sprite hijo que coincide con el item
        foreach (Transform child in board.itemsContainer)
        {
            var childSr = child.GetComponent<SpriteRenderer>();
            if (childSr != null && childSr.sprite == itemSprite)
            {
                return child.position;
            }
        }

        // Fallback: centro del container
        return board.itemsContainer.position;
    }

    private IEnumerator AnimateItemToDiscardRoutine(CardData item, PlayerData owner, Vector3? startWorldPos = null, float? scaleOverride = null)
    {
        // Un objeto del tablero va al descarte de SU mazo (un Trinket va al de Loot); una carta de la mano (tamaño 0.2) va al de su tipo
        CardType pileType = scaleOverride.HasValue ? item.cardType : ItemDiscardType(item);
        // Obtener el board del jugador para encontrar la posición world-space del item
        PlayerBoardDisplay board = null;
        if (UIRegistry.Instance != null)
        {
            UIRegistry.Instance.TryGetPlayerBoard(owner.playerId, out board);
        }

        // Crear una carta temporal world-space que vuele al descarte
        GameObject temp = new GameObject("DiscardItemAnim");
        SpriteRenderer sr = temp.AddComponent<SpriteRenderer>();
        
        // Sprite del item
        Sprite itemSprite = item.frontSprite;
        if (itemSprite == null && !string.IsNullOrEmpty(item.frontSpritePath))
        {
            itemSprite = Resources.Load<Sprite>(item.frontSpritePath);
        }
        sr.sprite = itemSprite;
        
        // Configurar sorting para que se vea por encima
        sr.sortingLayerName = "Default";
        sr.sortingOrder = 1000;

        // Usar la posición proporcionada si existe, si no buscar en el tablero
        Vector3 startPos;
        if (startWorldPos.HasValue)
        {
            startPos = startWorldPos.Value;
        }
        else if (board != null)
        {
            // Fallback: buscar en el tablero (caso donde aún no se eliminó)
            startPos = board.itemsContainer != null ? board.itemsContainer.position : board.transform.position;
            
            // Intentar encontrar el GameObject específico del item para posición exacta
            if (board.itemsContainer != null)
            {
                foreach (Transform child in board.itemsContainer)
                {
                    var childSr = child.GetComponent<SpriteRenderer>();
                    if (childSr != null && childSr.sprite == itemSprite)
                    {
                        startPos = child.position;
                        break;
                    }
                }
            }
        }
        else
        {
            Debug.LogWarning($"[GameManager] No se pudo determinar posición inicial para animar descarte de {item.cardName}");
            Destroy(temp);
            ResumeDiscardVisuals(pileType, refreshNow: true);
            ResolvePendingCoinGainAfterDiscard(pileType, null);
            yield break;
        }

        temp.transform.position = startPos;
        temp.transform.localScale = Vector3.one * (scaleOverride ?? 0.5f);

        // Posición de la pila de descarte en world-space
        Vector3 targetWorldPos = Vector3.zero;
        var targetScreen = TryGetDiscardPileScreenCenter(pileType);
        if (targetScreen.HasValue && Camera.main != null)
        {
            targetWorldPos = Camera.main.ScreenToWorldPoint(new Vector3(targetScreen.Value.x, targetScreen.Value.y, 10f));
            targetWorldPos.z = 0f;
        }
        else
        {
            // Fallback: mover hacia el centro superior de la pantalla
            if (Camera.main != null)
            {
                targetWorldPos = Camera.main.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.8f, 10f));
                targetWorldPos.z = 0f;
            }
        }

        // Animar vuelo con arco
        Vector3 midPoint = (startPos + targetWorldPos) * 0.5f;
        midPoint.y += 2f;
        Vector3[] path = new Vector3[] { startPos, midPoint, targetWorldPos };

        yield return temp.transform.DOPath(path, slideDuration, PathType.CatmullRom, PathMode.Full3D)
            .SetEase(slideEase)
            .WaitForCompletion();

        Destroy(temp);

        // Refrescar la pila de descarte visual
        ResumeDiscardVisuals(pileType, refreshNow: true);
        ResolvePendingCoinGainAfterDiscard(pileType, targetScreen);
    }

    private IEnumerator AnimateCardToDiscardRoutine(CardData card, Vector2 startScreenPos)
    {
        // Capa de animación
        RectTransform layer = animationLayer;
        if (layer == null)
        {
            if (playerHandUI != null)
            {
                var handCanvas = playerHandUI.GetComponentInParent<Canvas>();
                if (handCanvas != null) layer = handCanvas.transform as RectTransform;
            }
        }
        if (layer == null)
        {
            yield break;
        }

        // Tamaño de carta para la animación
        Vector2 size = animCardSize;
        RectTransform prefabRect = cardPrefab != null ? cardPrefab.GetComponent<RectTransform>() : null;
        if (usePrefabSizeForAnim && prefabRect != null && prefabRect.sizeDelta != Vector2.zero)
        {
            size = prefabRect.sizeDelta * prefabSizeAnimScale;
        }

        // Crear objeto temporal
        GameObject temp = new GameObject("DiscardAnimCard", typeof(RectTransform), typeof(Image));
        RectTransform tempRect = temp.GetComponent<RectTransform>();
        tempRect.SetParent(layer, worldPositionStays: false);
        tempRect.anchorMin = new Vector2(0.5f, 0.5f);
        tempRect.anchorMax = new Vector2(0.5f, 0.5f);
        tempRect.pivot = new Vector2(0.5f, 0.5f);
        tempRect.sizeDelta = size;

        // Posición inicial (convertir desde pantalla a local del layer)
        var canvas = layer.GetComponentInParent<Canvas>();
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, startScreenPos, canvas?.worldCamera, out var startLocal))
        {
            tempRect.anchoredPosition = startLocal;
        }
        else
        {
            tempRect.anchoredPosition = Vector2.zero;
        }

        // Sprite de la carta (frontal si está disponible)
        Image tempImg = temp.GetComponent<Image>();
        Sprite front = null;
        if (!string.IsNullOrEmpty(card.frontSpritePath))
        {
            front = Resources.Load<Sprite>(card.frontSpritePath);
        }
        if (front == null) front = card.frontSprite;
        if (front == null) front = cardBackSprite;
        tempImg.sprite = front;
        tempImg.raycastTarget = false;

        // Posición objetivo: centro de la pila de descarte del tipo de carta
        Vector2 targetLocal = Vector2.zero;
        var targetScreen = TryGetDiscardPileScreenCenter(card.cardType);
        if (targetScreen.HasValue)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, targetScreen.Value, canvas?.worldCamera, out targetLocal))
            {
                targetLocal = Vector2.zero;
            }
        }
        else
        {
            // Fallback: mover fuera de la pantalla arriba-derecha
            targetLocal = new Vector2(layer.rect.width * 0.6f, layer.rect.height * 0.6f);
        }

        yield return tempRect.DOAnchorPos(targetLocal, slideDuration).SetEase(slideEase).WaitForCompletion();
    Destroy(temp);

    // Reanudar visuals de descarte y refrescar la carta superior ahora que la animación llegó
    ResumeDiscardVisuals(card.cardType, refreshNow: true);

        // Si estamos esperando animación de monedas por Loot, lanzarla ahora que la carta llegó al descarte
        ResolvePendingCoinGainAfterDiscard(card.cardType, targetScreen);
    }

    /// <summary>
    /// GainCoinsEffect (vía ChangePlayerCoinsFromLoot) pospone la animación de ganancia de
    /// monedas hasta que la carta que la originó termine de volar al descarte, guardando el
    /// estado en pendingCoinWaitForDiscard/pendingCoinPlayer/pendingCoinAmount. Esto SOLO se
    /// resolvía desde el final de AnimateCardToDiscardRoutine — la rutina que usa la mano LOCAL
    /// cuando el propio dueño de la carta la juega. En red, cuando un jugador remoto juega una
    /// carta de monedas, la pantalla de los demás nunca corre esa rutina (su PlayerHandUI está
    /// bindeada a SU propio jugador, no al que jugó la carta) — solo corre AnimateItemToDiscardRoutine
    /// (vía ShowCardUsedAnnounce). Sin este método compartido, pendingCoinWaitForDiscard quedaba
    /// trabado en true para siempre en esas pantallas, y con él CUALQUIER ganancia de monedas
    /// por Loot posterior en esa pantalla (no solo la de esta carta) se posponía indefinidamente.
    /// </summary>
    private void ResolvePendingCoinGainAfterDiscard(CardType cardType, Vector2? fallbackScreenPos)
    {
        if (cardType != CardType.Loot || !pendingCoinWaitForDiscard) return;
        Debug.Log($"[GameManager][DIAG] ResolvePendingCoinGainAfterDiscard: resolviendo ganancia pendiente de {pendingCoinPlayer?.playerName} (+{pendingCoinAmount}).");
        if (CoinGainAnimator.Instance != null && pendingCoinPlayer != null && pendingCoinAmount != 0)
        {
            Vector2 startPos = pendingCoinAnimStartScreenPos ?? fallbackScreenPos ?? WorldToScreenPoint(Vector3.zero);
            CoinGainAnimator.Instance.PlayCoinGain(pendingCoinPlayer, pendingCoinAmount, startPos);
        }
        pendingCoinWaitForDiscard = false;
        pendingCoinPlayer = null;
        pendingCoinAmount = 0;
        pendingCoinAnimStartScreenPos = null;
        pendingCoinShouldDelay = false;
    }

    // Reloj de cuándo empezó la supresión activa de cada tipo (para el watchdog en Update()) —
    // ver comentario en el watchdog para el motivo.
    private readonly System.Collections.Generic.Dictionary<CardType, float> _discardSuppressStartTime = new System.Collections.Generic.Dictionary<CardType, float>();
    private const float DiscardSuppressWatchdogSeconds = 2.5f; // vuelos normales duran ~0.6s; generoso margen

    private void SuppressDiscardVisuals(CardType type)
    {
        if (_discardVisualSuppressCount.TryGetValue(type, out var c))
        {
            _discardVisualSuppressCount[type] = c + 1;
        }
        else
        {
            _discardVisualSuppressCount[type] = 1;
            _discardSuppressStartTime[type] = GameClock.Now;
        }
    }

    private void ResumeDiscardVisuals(CardType type, bool refreshNow)
    {
        if (_discardVisualSuppressCount.TryGetValue(type, out var c))
        {
            c = Mathf.Max(0, c - 1);
            if (c == 0) { _discardVisualSuppressCount.Remove(type); _discardSuppressStartTime.Remove(type); }
            else _discardVisualSuppressCount[type] = c;
        }
        if (refreshNow && UIRegistry.Instance != null)
        {
            if (UIRegistry.Instance.TryGetDiscardPile(type, out var pile))
            {
                pile.RefreshTop();
            }
            else
            {
                // Fallback: si aún no está registrado en UIRegistry (orden de inicialización), buscar en escena
                var allPiles = GameObject.FindObjectsByType<DiscardPileUI>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID);
                foreach (var p in allPiles)
                {
                    if (p != null && p.isDiscardPile && p.pileType == type)
                    {
                        p.RefreshTop();
                    }
                }
            }
        }
    }

    public bool ShouldSuppressDiscardVisuals(CardType type)
    {
        return _discardVisualSuppressCount.TryGetValue(type, out var c) && c > 0;
    }

    /// <summary>
    /// Prototipo de red: Suppress/ResumeDiscardVisuals se pensaron para el flujo hotseat,
    /// donde PlayerHandUI siempre está vinculada a quien sea que está descartando (sigue el
    /// turno). En red, PlayerHandUI queda fija al jugador local, así que cuando OTRO
    /// jugador descarta un Loot, nunca se dispara la animación que llama a
    /// ResumeDiscardVisuals — el contador queda incrementado para siempre y la pila de
    /// descarte deja de actualizarse para TODOS (es una bandera global, no por jugador).
    /// Este método fuerza el contador a cero y refresca la pila directamente, sin depender
    /// de que la animación (que no va a ocurrir) la desbloquee.
    /// </summary>
    internal void ForceClearDiscardSuppression(CardType type)
    {
        _discardVisualSuppressCount.Remove(type);
        _discardSuppressStartTime.Remove(type);
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetDiscardPile(type, out var pile))
        {
            pile.RefreshTop();
        }
    }

    /// <summary>
    /// Añade una carta a la mano del jugador actual con animación de robo (para recompensas).
    /// No cambia la fase del turno. Si ya hay otra animación de robo en curso, hace un fallback sin animación.
    /// </summary>
    public void AddCardToCurrentHandUIWithAnimation(CardData cardData, PlayerData forPlayer = null)
    {
        if (cardData == null)
        {
            Debug.LogWarning("[GameManager] AddCardToCurrentHandUIWithAnimation: cardData es NULL");
            return;
        }
        if (playerHandUI == null || cardPrefab == null)
        {
            Debug.LogWarning("[GameManager] No se pudo animar carta a la mano (falta PlayerHandUI/CardPrefab)");
            AddCardToCurrentHandUI(cardData);
            return;
        }
        if (isDrawing)
        {
            // Evitar animaciones concurrentes
            AddCardToCurrentHandUI(cardData);
            return;
        }

        var current = forPlayer ?? GetCurrentPlayer();
        PauseTurnTimer();
        StartCoroutine(DrawCardAnimationRoutine(cardData, current));
    }

    /// <summary>
    /// Reconstruye la mano visual para el jugador dado (para simulación local de multijugador).
    /// Elimina las cartas actuales del PlayerHandUI y crea nuevas basadas en player.hand.
    /// </summary>
    /// <summary>Cliente remoto: carta descartada por el servidor de MI mano → vuela del abanico al descarte (si no se encuentra, se reconstruye la mano).</summary>
    internal void Network_RemoveOwnHandCardWithFlight(PlayerData player, CardData card)
    {
        if (player == null) return;
        if (playerHandUI == null || card == null || !playerHandUI.RemoveCardFlyingToDiscard(player, card)) RebuildHandUIForPlayer(player);
    }

    public void RebuildHandUIForPlayer(PlayerData player)
    {
        if (playerHandUI == null || cardPrefab == null || player == null) return;

        // Limpiar UI actual
        playerHandUI.ResetHandVisual();
        playerHandUI.BindToPlayer(player);

        // Reconstruir cada carta de la mano
        foreach (var cardData in player.hand)
        {
            if (cardData == null) continue;

            // Obtener sprites frontal y trasero
            Sprite cardFrontSprite = null;
            if (!string.IsNullOrEmpty(cardData.frontSpritePath))
            {
                cardFrontSprite = Resources.Load<Sprite>(cardData.frontSpritePath);
                if (cardFrontSprite == null && cardData.frontSprite != null)
                {
                    cardFrontSprite = cardData.frontSprite;
                }
            }
            else if (cardData.frontSprite != null)
            {
                cardFrontSprite = cardData.frontSprite;
            }

            GameObject cardGO = Instantiate(cardPrefab, playerHandUI.transform);
            CardUI cardUI = cardGO.GetComponent<CardUI>();
            if (cardUI != null)
            {
                cardUI.SetCardData(cardData, cardFrontSprite, cardBackSprite);
            }

            RectTransform rect = cardGO.GetComponent<RectTransform>();
            if (rect != null)
            {
                playerHandUI.AddCardToHand(rect);
            }
        }

        // Organizar visualmente
        playerHandUI.ArrangeCards();
    }

    #endregion

    #region Turn System

    /// <summary>
    /// Inicia el turno de un jugador
    /// </summary>
    public void StartPlayerTurn(int playerIndex)
    {
        NotifyTurnStartingForSave(playerIndex); // autoguardado silencioso (antes de cualquier efecto del turno)
        ShopCursesArmed = true; // ya empezó la partida: las maldiciones de la tienda pueden volver al mazo (todos ven la animación)
        _endTurnTriggersFired = false; _endOfTurnResolving = false; _endTurnHandChecked = false; _mustAttackPenaltyChecked = false;
        ResetPurchases(); ClearDoubleLoot(); ClearMandatoryAttacks(); // compras del turno; Two of Clubs y los ataques obligatorios duran el turno
        _activeDiedThisTurn = false;
        ClearForcedAttack(); // Monster Manual: solo dura el turno en que se usó
        ClearSiblingMarks(); // Sibling Rivalry: "la próxima vez ... en este turno"
        ClearTurnRollBuffs(); // Telepathy for Dummies / Red Candle: duran hasta el final del turno
        ResendPlayerAttacks(); // el cliente pudo recalcular su ataque sin la habitación (Might for the Meek...) al armar el tablero
        _turnSerial++;
        deckOnlyAttacks.Clear();
        // Debug.Log($"[GameManager] ===== INICIANDO TURNO DEL JUGADOR {playerIndex} =====");
        // Habilitar anuncios de turno a partir del primer StartPlayerTurn
        if (!isReadyForTurnAnnouncements)
        {
            isReadyForTurnAnnouncements = true;
            // Debug.Log("[GameManager] isReadyForTurnAnnouncements = true");
        }
        currentPlayerIndex = playerIndex;
        ClearAllCombatHighlights(); // por si algún resaltado azul quedó pegado del turno anterior
        HideCombatMarker();
        if (playerIndex >= 0 && playerIndex < players.Count && !NetworkPrototypeHelper.IsRemoteClient) ReviveFromRoundOne(players[playerIndex]);
        // 1 jugada de Loot y la habilidad del personaje recargada para quien empieza su turno
        if (playerIndex >= 0 && playerIndex < players.Count) ResetLootStateForTurn(players[playerIndex]);
        _attackedThisTurn.Clear(); // Battle Royale: nadie ha sido atacado aún este turno
        if (!NetworkPrototypeHelper.IsRemoteClient) ClearBonusLootPlays(); // Library Card: "en este turno"
        foreach (var tp in players) ResetTurnTriggers(tp); // "una vez por turno": la X roja se quita al empezar CUALQUIER turno (también los de otros jugadores)
        
        // Cerrar cualquier preview de carta que haya quedado abierta del turno anterior
        if (CardPreviewUI.Instance != null)
        {
            CardPreviewUI.Instance.HidePreview();
        }

        ChangePhase(GamePhase.Start);
        
        // Efectos de inicio de turno
        ProcessStartTurnEffects();

        // Reset prioridad del turno (jugador activo comienza con prioridad)
        if (EffectStackManagerInstance != null)
        {
            EffectStackManagerInstance.BeginTurnPriority();
        }
        
        // Debug.Log($"[GameManager] Disparando evento OnPlayerTurnChanged para jugador {playerIndex}");
        // Debug.Log($"[GameManager] TurnAnnouncerUI != null: {turnAnnouncerUI != null}");
        
        // Disparar evento de cambio de turno (esto mostrará "Turno de <Jugador>")
        OnPlayerTurnChanged?.Invoke(playerIndex);

        // Iniciar/Resetear temporizador de turno
        if (useTurnTimer)
        {
            turnTimeRemaining = Mathf.Max(0f, turnDurationSeconds);
            turnTimerActive = true;
            _turnTimeExpired = false; _expiredIdleSince = -1f;
            OnTurnTimerUpdated?.Invoke(turnTimeRemaining, turnDurationSeconds);
            // Debug.Log($"[GameManager] Timer iniciado: {turnTimeRemaining}s");
        }
        else
        {
            turnTimerActive = false;
            // Debug.Log("[GameManager] Timer desactivado");
        }
        
        // Esperar a que termine el anuncio del turno antes de pasar a Draw
        if (turnAnnouncerUI != null)
        {
            // Debug.Log("[GameManager] Esperando animación del TurnAnnouncer...");
            System.Action onTurnAnnounceComplete = null;
            onTurnAnnounceComplete = () =>
            {
                // Debug.Log("[GameManager] Animación de turno completada, cambiando a Draw");
                turnAnnouncerUI.OnAnimationComplete -= onTurnAnnounceComplete;
                ChangePhase(GamePhase.Draw);
            };
            turnAnnouncerUI.OnAnimationComplete += onTurnAnnounceComplete;
        }
        else
        {
            Debug.LogWarning("[GameManager] TurnAnnouncerUI es NULL! Pasando a Draw inmediatamente");
            // Sin UI, pasar inmediatamente a Draw
            ChangePhase(GamePhase.Draw);
        }

        // Resetear ataques disponibles del jugador activo
        EnsureAttackBudgetForAllPlayers(1);
        remainingAttacksByPlayer[currentPlayerIndex] = 1;
        if (currentPlayerIndex >= 0 && currentPlayerIndex < players.Count && players[currentPlayerIndex] != null)
            players[currentPlayerIndex].extraAttacksGranted = 0; // Champion Belt / Bum-Bo!: ReconcileExtraAttacks los vuelve a sumar
        if (players != null) foreach (var pp in players) if (pp != null) { pp.optionalExtraAttacks = 0; RefreshExtraAttackBadge(pp); } // espada dorada: nuevo turno
        ResetRoomAttackStateForTurn(currentPlayerIndex >= 0 && currentPlayerIndex < players.Count ? players[currentPlayerIndex] : null); // Blood Lust / Blind Rage: la vena

        // Sanear estado de combate por si quedó residual
        if (!NetworkPrototypeHelper.IsRemoteClient) ClearGusCombatState(); // unidos de Gus / Sibling Rivalry de un ataque que no terminó
        isInCombat = false;
        combatPlayer = null;
        combatSlot = null;
        combatAwaitingRoll = false;
        combatIsRolling = false;
        combatRollRequested = false;

        // Simulación: actualizar la mano local para que muestre la del jugador actual
        if (simulateLocalHandFollowsCurrentTurn && playerHandUI != null)
        {
            var current = GetCurrentPlayer();
            if (current != null)
            {
                RebuildHandUIForPlayer(current);
            }
        }
    }

    /// <summary>
    /// Cambia la fase del turno
    /// </summary>
    public void ChangePhase(GamePhase newPhase)
    {
        currentPhase = newPhase;
        OnPhaseChanged?.Invoke(newPhase);
        
        // Debug.Log($"[GameManager] Phase changed to: {newPhase}");

        // Fase de robo: se roba 1 carta de loot DIRECTO apenas termina la animación de "Es el turno de X"
        // (sin ventana de 5 s: las respuestas ahora van por la cadena de efectos).
        // Solo el servidor roba: el cliente también corre StartPlayerTurn(0) al terminar su setup, y robaba por su cuenta la cima
        // de su copia del mazo; luego le llegaba la misma carta del servidor → carta duplicada en la mano al empezar la partida
        if (newPhase == GamePhase.Draw && !NetworkPrototypeHelper.IsRemoteClient)
        {
            TryDrawCardWithAnimation();
        }
        if (newPhase == GamePhase.Draw || newPhase == GamePhase.Action) ResyncRoundOneDeath();

        // Hook: fase End limpia pila de efectos sobrantes
        if (newPhase == GamePhase.End && EffectStackManagerInstance != null)
        {
            EffectStackManagerInstance.ClearAll();
        }
    }

    internal Sprite DiceFaceSprite(int value) => diceRollerUI != null ? diceRollerUI.GetFaceSprite(value) : null;

    /// <summary>¿Hay cadena, decisión de carta o animación de loot en curso? El jugador no puede pasar de turno hasta que acabe.</summary>
    private bool _endTurnAfterRefill;
    private bool _endTurnAfterDeaths; // otro jugador murió (Soulbond...) y aún paga sus penalizaciones: el turno termina después

    private System.Collections.IEnumerator EndTurnAfterDeathsRoutine(PlayerData ending)
    {
        float idle = 0f;
        while ((_deathPenaltyInProgress || _deathOrderQueue.Exists(q => q != null)) && idle < 4f)
        {
            if (!_deathPenaltyInProgress && !Chain.IsRunning && !IsCardDecisionOpen) idle += GameClock.DeltaTime; // red de seguridad: alguien en la cola que nunca paga
            else idle = 0f;
            yield return null;
        }
        yield return new WaitForSeconds(0.2f);
        _endTurnAfterDeaths = false;
        if (GetCurrentPlayer() == ending) EndCurrentTurn();
    }
    private System.Collections.IEnumerator EndTurnAfterRefillRoutine(PlayerData ending)
    {
        while (MonsterRefillPending) yield return null;
        yield return new WaitForSeconds(0.3f);
        _endTurnAfterRefill = false;
        if (GetCurrentPlayer() == ending) EndCurrentTurn();
    }

    public bool IsTurnEndBlockedByActivity()
    {
        if (Chain != null && Chain.IsRunning) return true;
        if (IsCardDecisionOpen) return true;
        if (MonsterRefillPending || RollGlobalsPending) return true;
        if (MandatoryAttackBlocks(GetCurrentPlayer())) return true; // Ambush / Conquest: aún debe atacar
        if (ForcedAttackBlocks(GetCurrentPlayer())) return true; // Monster Manual: primero hay que atacar a ese monstruo
        if (currentPhase == GamePhase.Start || currentPhase == GamePhase.Draw) return true; // primero hay que lootear
        if (CharacterSelectionUI.Instance != null && CharacterSelectionUI.Instance.IsPanelOpen) return true; // eligiendo personajes
        foreach (var kv in _lootInFlight) if (kv.Value > 0) return true;
        return false;
    }

    /// <summary>
    /// Termina el turno del jugador actual
    /// </summary>
    public void EndCurrentTurn()
    {
        if (SetupIntroRunning || IsGameOver) return; // la partida aún no empezó (presentación de almas globales) o ya terminó
        if (pvpInProgress && GetCurrentPlayer() != null && GetCurrentPlayer().health > 0) return; // ataque a un jugador en curso
        // No permitir terminar turno en medio de un combate
        if (isInCombat)
        {
            Debug.LogWarning($"[GameManager][DIAG] EndCurrentTurn bloqueado: isInCombat=true (combatPlayer={(combatPlayer == null ? "NULL" : combatPlayer.playerName)}, combatSlot={(combatSlot == null ? "NULL" : combatSlot.name)}, turnTimerPauseCount={turnTimerPauseCount}, awaitingDeckOverlayPlacement={awaitingDeckOverlayPlacement})");
            return;
        }
        // No permitir terminar turno mientras se está eligiendo dónde colocar un monstruo
        // revelado del mazo (ver BeginAttackDeckTop/ConfirmDeckOverlayPlacement) — de lo
        // contrario el estado awaitingDeckOverlayPlacement/pendingDeckOverlayMonster queda
        // huérfano (ni se coloca el monstruo ni se libera nunca) y bloquea cualquier futuro
        // ataque al mazo por el resto de la partida.
        if (awaitingDeckOverlayPlacement)
        {
            Debug.LogWarning("[GameManager][DIAG] EndCurrentTurn bloqueado: awaitingDeckOverlayPlacement=true (eligiendo slot para el monstruo revelado del mazo).");
            return;
        }
        // No permitir terminar turno mientras se está eligiendo el objetivo de una carta
        // (p.ej. una bomba) — esto cubre al HOST jugando localmente (TargetingManager corre en
        // su propia pantalla). Para un cliente remoto, el pendiente equivalente vive en
        // NetworkGameBridge._pendingTargetPlay y ya se chequea por separado en
        // RequestEndTurnServerRpc antes de llegar acá.
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)
        {
            Debug.LogWarning("[GameManager][DIAG] EndCurrentTurn bloqueado: hay una selección de objetivo en curso (TargetingManager.IsTargeting=true).");
            return;
        }
        // No permitir terminar turno mientras algún jugador (activo o no) está pagando una
        // penalización de muerte y todavía tiene que elegir qué descartar (ApplyDeathPenaltiesRoutine).
        if (awaitingLootDiscardSelection || awaitingItemDiscardSelection)
        {
            Debug.LogWarning($"[GameManager][DIAG] EndCurrentTurn bloqueado: hay una penalización de muerte pendiente de elegir (awaitingLootDiscardSelection={awaitingLootDiscardSelection}, awaitingItemDiscardSelection={awaitingItemDiscardSelection}).");
            return;
        }
        // Otro jugador murió en este turno y todavía paga sus penalizaciones: el turno pasa cuando termine (no en el turno siguiente)
        if (_deathPenaltyInProgress || _deathOrderQueue.Exists(q => q != null))
        {
            if (!_endTurnAfterDeaths) { _endTurnAfterDeaths = true; StartCoroutine(EndTurnAfterDeathsRoutine(GetCurrentPlayer())); }
            return;
        }
        // Sleight of Hand en curso (el dueño está eligiendo/ordenando): no terminar el turno todavía
        if (_deckRearrange != null) return;
        // Consulta "¿pasar de habitación?" abierta: esperar la respuesta
        if (IsRoomPromptOpen) return;
        // Se está reponiendo un espacio de monstruo o resolviendo un evento/maldición revelado: esperar a que termine
        if (MonsterRefillPending)
        {
            // Se reintenta solo al terminar: quien pidió terminar el turno (una muerte, fin de tiempo, el botón) no vuelve a pedirlo
            if (!_endTurnAfterRefill) { _endTurnAfterRefill = true; StartCoroutine(EndTurnAfterRefillRoutine(GetCurrentPlayer())); }
            return;
        }
        // Ya se está eligiendo qué descartar por exceso de mano: esperar a que termine
        if (_endTurnDiscardRunning) return;

        // Regla: al final del turno solo se pueden conservar maxHandSize cartas de Loot; hay que
        // descartar el exceso (el jugador elige) ANTES de pasar de turno.
        // Orden: primero se descarta el exceso de mano y DESPUÉS se disparan los "al final de tu turno" (Starter Deck: descartas
        // hasta 10 y luego looteas 2). Lo que se gane en ese momento ya no obliga a descartar otra vez.
        var endingPlayer = GetCurrentPlayer();
        // Ataque obligatorio pendiente (Ambush / Conquest / Monster Manual): no se puede pasar el turno. Solo si se ACABÓ EL TIEMPO
        // sin hacerlo, el turno termina igual y se paga la penalidad: descarta 1 carta de Loot (la elige)
        if (_mustAttackPenaltyRunning) return;
        if (!_mustAttackPenaltyChecked && endingPlayer != null && (MandatoryAttackBlocks(endingPlayer) || ForcedAttackBlocks(endingPlayer)))
        {
            if (!_turnTimeExpired) return; // aún debe atacar
            _mustAttackPenaltyChecked = true;
            if (LootInHand(endingPlayer).Count > 0)
            {
                turnTimerActive = false;
                StartCoroutine(MustAttackPenaltyRoutine(endingPlayer));
                return;
            }
        }
        if (!_endTurnHandChecked && endingPlayer != null && endingPlayer.hand.Count > MaxHandSizeFor(endingPlayer))
        {
            turnTimerActive = false;
            StartCoroutine(EndTurnDiscardRoutine(endingPlayer));
            return;
        }
        _endTurnHandChecked = true;
        if (FireEndOfTurnTriggersAndWait(endingPlayer)) return; // maldiciones (Curse of Greed): su efecto se resuelve antes de pasar el turno

        // Detener temporizador del turno actual
        turnTimerActive = false;
        ChangePhase(GamePhase.End);
        ProcessEndTurnEffects();

        // Pasar al siguiente jugador
        int nextPlayer = NextTurnIndex(); // The Sun: puede repetir el turno del mismo jugador
        StartPlayerTurn(nextPlayer);
    }

    private bool _endTurnDiscardRunning;
    private bool _endTurnHandChecked; // el exceso de mano de este fin de turno ya se descartó
    private bool _mustAttackPenaltyChecked, _mustAttackPenaltyRunning; // penalidad por no cumplir un ataque obligatorio (una vez por fin de turno)

    private System.Collections.IEnumerator MustAttackPenaltyRoutine(PlayerData player)
    {
        _mustAttackPenaltyRunning = true;
        LogGame($"{player.playerName} se quedó sin tiempo sin hacer su ataque obligatorio: descarta 1 carta de Loot.");
        try { yield return DiscardLootCountRoutine(player, 1); }
        finally { _mustAttackPenaltyRunning = false; }
        yield return new WaitForSeconds(0.3f);
        if (GetCurrentPlayer() == player) EndCurrentTurn();
    }

    /// <summary>
    /// Fin de turno con más cartas de Loot que el máximo de mano: el jugador elige una por una cuál
    /// descartar (misma UI/red que la penalización de muerte; 30 s por carta, luego al azar) hasta
    /// quedar en el máximo, y recién entonces se termina el turno.
    /// </summary>
    private System.Collections.IEnumerator EndTurnDiscardRoutine(PlayerData player)
    {
        _endTurnDiscardRunning = true;
        if (player != null && player.hand.Count > MaxHandSizeFor(player))
        {
            var options = new System.Collections.Generic.List<CardData>();
            foreach (var c in player.hand) if (c != null && c.cardType == CardType.Loot) options.Add(c);
            int excess = Mathf.Min(player.hand.Count - MaxHandSizeFor(player), options.Count);

            if (excess > 0)
            {
                // Se eligen TODAS las cartas a descartar (se van marcando) y recién entonces se descartan juntas
                var chosenList = new System.Collections.Generic.List<CardData>();
                BeginLootDiscardSelection(player, sel => { if (sel != null && !chosenList.Contains(sel)) chosenList.Add(sel); }, excess);

                float elapsed = 0f;
                float timeout = GameClock.NoLimit; // sin tiempo: el jugador elige
                while (awaitingLootDiscardSelection && elapsed < timeout)
                {
                    elapsed += GameClock.DeltaTime;
                    yield return null;
                }
                if (awaitingLootDiscardSelection)
                {
                    OnLootDiscardSelectionTimedOut?.Invoke(player);
                }

                // Limpiar el estado de selección (ConfirmLootDiscardSelection ya lo hace al completar; el timeout no)
                awaitingLootDiscardSelection = false;
                lootSelectionPlayer = null;
                onLootDiscardSelected = null;
                pendingLootSelectionCandidate = null;
                _lootDiscardNeeded = 1;
                _lootDiscardPicked.Clear();
                SetSelectionOverlay(false);
                if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage();

                // Completar al azar las que faltaron (timeout)
                chosenList.RemoveAll(c => c == null || !player.hand.Contains(c));
                var pool = new System.Collections.Generic.List<CardData>();
                foreach (var c in player.hand) if (c != null && c.cardType == CardType.Loot && !chosenList.Contains(c)) pool.Add(c);
                while (chosenList.Count < excess && pool.Count > 0)
                {
                    int r = UnityEngine.Random.Range(0, pool.Count);
                    chosenList.Add(pool[r]); pool.RemoveAt(r);
                }

                // Descartar todas de golpe: animaciones escalonadas, una espera final
                foreach (var chosen in chosenList)
                {
                    Vector3? startPos = TryGetPlayerHandWorldPosition(player);
                    int handIndex = player.hand.IndexOf(chosen);
                    DiscardCard(player, chosen);
                    OnDeathPenaltyLootDiscarded?.Invoke(player, chosen, handIndex); // sincroniza el descarte (y su animación) en los demás clientes
                    if (!IsLocalPlayer(player))
                    {
                        if (startPos.HasValue) AnimateItemToDiscard(chosen, player, startPos.Value, 0.2f); // 0.2 = tamaño de carta de Loot
                        else ResumeDiscardVisuals(chosen.cardType, refreshNow: true);
                    }
                    yield return new WaitForSeconds(0.15f);
                }
                // Esperar a que los vuelos terminen y la pila de descarte se actualice ANTES de pasar de turno
                yield return new WaitForSeconds(slideDuration + 0.3f);
                float flightWait = 0f;
                while (ShouldSuppressDiscardVisuals(CardType.Loot) && flightWait < 3f)
                {
                    flightWait += GameClock.DeltaTime;
                    yield return null;
                }
            }
        }
        _endTurnDiscardRunning = false;
        _endTurnHandChecked = true;
        EndCurrentTurn();
    }

    #endregion

    #region Card Actions

    #region Dice
    // ============================================================
    // CADENA DE EFECTOS (The Stack). Ver ChainManager: cada carta de Loot jugada, objeto/habilidad
    // activado y tirada de dado entra como un ESLABÓN; el costo se paga al declararlo y el efecto
    // ocurre al RESOLVER (LIFO, al cerrarse la ventana de respuesta). Si nadie puede responder se
    // resuelve de inmediato, sin esperar.
    // ============================================================

    [Header("Cadena de efectos")]
    [Tooltip("Reglas: 1 jugada de Loot por turno + la habilidad del personaje (extra en tu turno, o responder fuera de turno). Desactivar para volver a jugadas de Loot ilimitadas en tu turno.")]
    [SerializeField] private bool enforceLootPlayLimit = true;

    private ChainManager _chain;
    public ChainManager Chain { get { if (_chain == null) InitChain(); return _chain; } }

    // Eventos para UI y red (los dispara el motor en el servidor y los Network_MirrorChain* en los clientes)
    public event Action<ChainLink, int> OnChainLinkAdded;
    public event Action<float> OnChainWindowOpened;
    public event Action<float> OnChainWindowRestarted;
    public event Action OnChainWindowClosed;
    public event Action<ChainLink> OnChainLinkResolving;
    public event Action<ChainLink> OnChainLinkCancelled;
    public event Action<ChainLink, ChainLinkState> OnChainLinkResolved;
    public event Action OnChainClosed;
    public event Action<int, int, bool> OnChainRollChanged;   // linkId, nuevo valor, ¿reroll?
    public event Action<PlayerData> OnPlayerLootStateChanged; // lootPlaysRemaining / characterAbilityReady cambiaron
    public event Action<PlayerData, CardData> OnItemStateChanged; // counters/isReady/alma de un objeto cambiaron al RESOLVER
    // Se perdió una moneda con animación (penalización de muerte): los clientes reproducen el vuelo jugador -> mazo de Loot.
    public event Action<PlayerData, int> OnCoinLossAnimation;

    private void InitChain()
    {
        _chain = new ChainManager();
        _chain.GetResponders = GetChainResponders;
        _chain.GetPassers = GetChainPassers;
        _chain.ResolutionHold = () => _deckRearrange != null || _cardDecision != null || _resolvePickPending > 0 || _rollsInFlight > 0 || _charEffectBusy > 0 || awaitingLootDiscardSelection || _abaddonPending > 0;
        _chain.VisualHold = () => TreasureRevealActive || ChainUI.RollBuffAnimating; // también la flecha de un bufo sobre una tirada
        _chain.StartHold = () => TreasureRevealActive;
        _chain.SuppressWindows = () => _endOfTurnResolving && _specialsInProgress == 0; // un evento revelado (Devil Deal...) siempre deja responder // efectos de fin de turno: se resuelven sin ventana de respuesta // Wheel of Fortune da un tesoro: la ventana (Cheese Grater...) espera su animación
        _chain.IsSomeoneBusy = () => (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)
            || (NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.HasPendingSelection)
            || _abilityCostPending > 0; // eligiendo qué Loot descartar para pagar una habilidad (IBS...): lo que quiere cancelar no debe resolverse antes
        _chain.OnLinkAdded += (l, i) => OnChainLinkAdded?.Invoke(l, i);
        _chain.OnWindowOpened += s =>
        {
            if (!NetworkPrototypeHelper.IsRemoteClient) PauseTurnTimer();
            OnChainWindowOpened?.Invoke(s);
        };
        _chain.OnWindowRestarted += s => OnChainWindowRestarted?.Invoke(s);
        _chain.OnWindowClosed += () =>
        {
            if (!NetworkPrototypeHelper.IsRemoteClient) ResumeTurnTimer();
            OnChainWindowClosed?.Invoke();
        };
        _chain.OnLinkResolving += l => OnChainLinkResolving?.Invoke(l);
        _chain.OnLinkCancelled += l => OnChainLinkCancelled?.Invoke(l);
        _chain.OnLinkResolved += (l, s) => OnChainLinkResolved?.Invoke(l, s);
        _chain.OnChainClosed += () => OnChainClosed?.Invoke();
    }

    /// <summary>Apila un eslabón y, si no hay una cadena en marcha, la arranca (síncrona si nadie puede responder).</summary>
    public ChainLink PushChainLink(ChainLink link)
    {
        var l = Chain.Add(link);
        CancelIfSilencedSource(l); // Dead Weight: un monstruo silenciado no tiene habilidades (sus efectos se cancelan)
        if (_chainBatchDepth == 0 && !Chain.IsRunning) StartCoroutine(Chain.Run());
        return l;
    }

    // Varios eslabones que deben quedar apilados ANTES de que la cadena empiece a resolver (p.ej. una tirada y el trigger que la modifica).
    private int _chainBatchDepth;
    internal void BeginChainBatch() { _chainBatchDepth++; }
    internal void EndChainBatch()
    {
        _chainBatchDepth = Mathf.Max(0, _chainBatchDepth - 1);
        if (_chainBatchDepth == 0 && !Chain.IsRunning && Chain.Links.Count > 0) StartCoroutine(Chain.Run());
    }

    /// <summary>Con la ventana abierta, TODOS los jugadores vivos deben pasar (no solo los que tienen algo que jugar: así nadie deduce quién tiene respuesta).</summary>
    private List<PlayerData> GetChainPassers()
    {
        var result = new List<PlayerData>();
        // Trinity Shield: quien no puede jugar Loot ni activar nada en este turno pasa solo (no se le pregunta)
        foreach (var p in players) if (p != null && p.health > 0 && !TrinityShieldBlocks(p)) result.Add(p);
        return result;
    }

    /// <summary>Jugadores vivos que pueden responder ahora (habilidad de objeto marcada o Loot de respuesta + permiso de jugarlo).</summary>
    private List<PlayerData> GetChainResponders()
    {
        var result = new List<PlayerData>();
        foreach (var p in players)
        {
            if (p == null || p.health <= 0) continue;
            if (AnyResponseAbility(p.activeItems, p) || AnyResponseAbility(p.passiveItems, p) || HasResponseLoot(p))
                result.Add(p);
        }
        return result;
    }

    private bool AnyResponseAbility(List<CardData> items, PlayerData p)
    {
        foreach (var item in items)
        {
            if (item == null || item.abilities == null) continue;
            for (int i = 0; i < item.abilities.Count; i++)
            {
                if (item.abilities[i] != null && item.abilities[i].usableInResponse && CanActivateAbility(p, item, i)) return true;
            }
        }
        return false;
    }

    /// <summary>¿Esta carta de Loot cuenta como respuesta? Las marcadas "en respuesta" siempre; el jugador activo, en su turno, puede responder con cualquiera (monedas incluidas).</summary>
    public bool LootUsableInResponse(PlayerData p, CardData c) => c != null && (c.usableInResponse || (p != null && p == GetCurrentPlayer()));

    private bool HasResponseLoot(PlayerData p)
    {
        if (!CanPlayLoot(p)) return false;
        foreach (var c in p.hand)
        {
            // Loot de respuesta jugable AHORA (p.ej. Butter Bean solo si hay algo que cancelar)
            if (c != null && c.cardType == CardType.Loot && LootUsableInResponse(p, c) && CanPlayLootCard(p, c)) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- Jugadas de Loot / habilidad del personaje

    /// <summary>¿Hay algún eslabón pendiente de uno de estos tipos (null/vacío = cualquiera) que una carta de cancelar pueda apuntar?</summary>
    public bool HasChainLinkTargets() { return HasCancellableLink(null); }

    private ChainLinkKind[] _linkSelectionKinds;

    /// <summary>La próxima selección de eslabón (BeginTargetSelection) solo admite los tipos que cancela la carta/habilidad 'source'.</summary>
    // Índice del jugador que no puede elegirse como objetivo en la próxima selección (Joker: no a sí mismo); -1 = ninguno
    private int _excludeSelfTargetIdx = -1;

    /// <summary>Antes de BeginTargetSelection: si algún efecto de 'card' excluye a su dueño, ese jugador no se resalta ni se puede elegir.</summary>
    public void SetSelfTargetExclusion(int ownerIdx, CardData card)
    {
        _excludeSelfTargetIdx = -1;
        var so = card != null ? card.sourceScriptableObject : null;
        if (so == null || so.effects == null || ownerIdx < 0) return;
        foreach (var e in so.effects) if (e != null && e.ExcludeSelfTarget) { _excludeSelfTargetIdx = ownerIdx; return; }
    }

    public void SetLinkSelectionSource(CardData source, int abilityIndex = -1)
    {
        _linkSelectionKinds = null;
        if (source == null) return;
        IEnumerable<CardEffect> effects = null;
        if (abilityIndex >= 0 && source.abilities != null && abilityIndex < source.abilities.Count) effects = source.abilities[abilityIndex]?.effects;
        else if (source.sourceScriptableObject != null) effects = source.sourceScriptableObject.effects;
        if (effects == null) return;
        foreach (var e in effects)
        {
            if (e is CancelLinkEffect cl && cl.allowedKinds != null && cl.allowedKinds.Length > 0) { _linkSelectionKinds = cl.allowedKinds; return; }
            if (e is RoomRollTableEffect rt && rt.entries != null) // Pills!: la cancelación está dentro de la tabla de la tirada
                foreach (var en in rt.entries)
                    if (en != null && en.effects != null)
                        foreach (var fx in en.effects)
                            if (fx is CancelLinkEffect cl2 && cl2.allowedKinds != null && cl2.allowedKinds.Length > 0) { _linkSelectionKinds = cl2.allowedKinds; return; }
            if (e is RollModifierEffect) { _linkSelectionKinds = new[] { ChainLinkKind.Roll }; return; } // efectos de tirada: solo se eligen tiradas
        }
    }

    public bool HasCancellableLink(ChainLinkKind[] kinds)
    {
        foreach (var l in Chain.Links)
        {
            if (l.state != ChainLinkState.Pending) continue;
            if (l.card != null && l.card.cardType == CardType.Room) continue; // las habitaciones no se pueden cancelar
            if (!ChainLink.IsCancellable(l.kind, l.card)) continue;               // ni efectos pasivos ni Trinkets
            if (kinds == null || kinds.Length == 0 || Array.IndexOf(kinds, l.kind) >= 0) return true;
        }
        return false;
    }

    /// <summary>
    /// ¿Puede 'p' jugar ESTA carta de Loot ahora? Además del permiso general (CanPlayLoot), cada
    /// efecto de la carta puede exigir condiciones propias (p.ej. Butter Bean necesita un eslabón
    /// que cancelar).
    /// </summary>
    public bool CanPlayLootCard(PlayerData p, CardData card)
    {
        if (card == null) return false;
        bool admiration = IsAdmirationFreeCard(p, card) && p.health > 0; // Distant Admiration: jugada gratis (también mientras se resuelve su eslabón)
        if (!admiration && !CanPlayLoot(p)) return false;
        var so = card.sourceScriptableObject;
        if (so != null && so.effects != null)
        {
            foreach (var e in so.effects)
            {
                if (e != null && !e.CanPlayNow(this, p)) return false;
            }
        }
        return true;
    }


    /// <summary>
    /// Mientras una cadena se resuelve (y no hay ventana de respuesta abierta) nadie puede jugar Loot ni activar objetos:
    /// solo se puede responder dentro de la ventana. Sin esto el jugador del turno podía jugar cartas a mitad de la
    /// resolución (p.ej. mientras Sleight of Hand esperaba el orden del mazo).
    /// </summary>
    private bool ChainBlocksPlays => (Chain.IsRunning || Chain.IsResolving) && !Chain.IsWindowOpen;

    /// <summary>Diagnóstico: por qué 'p' puede o no jugar Loot / responder ahora (para logs).</summary>
    public string ExplainLootPermission(PlayerData p)
    {
        if (p == null) return "jugador null";
        var cur = GetCurrentPlayer();
        return $"{p.playerName}#{p.playerId}: vida={p.health}, esDelTurno={(cur == p)}, fase={currentPhase}, ventanaAbierta={Chain.IsWindowOpen}, " +
               $"habilidadLista={p.characterAbilityReady}, jugadasLibres={p.lootPlaysRemaining}, CanPlayLoot={CanPlayLoot(p)}";
    }

    /// <summary>
    /// ¿Puede 'p' jugar una carta de Loot ahora? Jugador del turno: en su fase de acción, con una
    /// jugada gratis o la habilidad del personaje lista. Cualquier otro: solo con la ventana de
    /// respuesta abierta y la habilidad del personaje lista.
    /// </summary>
    public bool CanPlayLoot(PlayerData p)
    {
        if (p == null || p.health <= 0) return false;
        if (TrinityShieldBlocks(p)) return false; // Trinity Shield: en el turno de su dueño nadie más juega Loot
        if (FamineBlocksLoot(p)) return false; // Shadow of Famine: una carta de Loot por turno
        if (ChainBlocksPlays) return false;
        var current = GetCurrentPlayer();
        if (current == p)
        {
            if (currentPhase != GamePhase.Action) return false;
            if (_turnTimeExpired && !isInCombat && !Chain.IsWindowOpen) return false; // tiempo agotado: ya no se juegan cartas nuevas (sí respuestas)
            return !enforceLootPlayLimit || p.lootPlaysRemaining > 0 || p.characterAbilityReady || p.unlimitedLootPlays || p.bonusLootPlays > 0;
        }
        return Chain.IsWindowOpen && (p.characterAbilityReady || p.unlimitedLootPlays); // fuera de tu turno: solo con la habilidad del personaje
    }

    /// <summary>Gasta la jugada gratis del turno y, si no queda, la habilidad del personaje.</summary>
    private void SpendLootPlay(PlayerData p)
    {
        bool isCurrent = GetCurrentPlayer() == p;
        if (p.unlimitedLootPlays && (!isCurrent || p.lootPlaysRemaining <= 0)) { OnPlayerLootStateChanged?.Invoke(p); return; } // Box!: no gasta nada
        if (isCurrent)
        {
            if (!enforceLootPlayLimit) return;
            if (p.lootPlaysRemaining > 0) p.lootPlaysRemaining--;
            else if (p.bonusLootPlays > 0) p.bonusLootPlays--; // Library Card
            else p.characterAbilityReady = false;
        }
        else
        {
            p.characterAbilityReady = false;
        }
        OnPlayerLootStateChanged?.Invoke(p);
    }

    /// <summary>Al empezar el turno de 'p': 1 jugada de Loot y la habilidad del personaje se recarga.</summary>
    private void ResetLootStateForTurn(PlayerData p)
    {
        if (p == null) return;
        p.extraLootPlaysGranted = ExtraLootPlays(p);
        p.lootPlaysRemaining = 1 + p.extraLootPlaysGranted; // Belly Button: +1
        if (!BlocksCharacterRecharge(p)) p.characterAbilityReady = true; // Mama Haunt: el personaje no se recarga
        OnPlayerLootStateChanged?.Invoke(p);
    }

    internal void Network_MirrorCoinLossAnimation(PlayerData p, int amount)
    {
        if (p == null || CoinGainAnimator.Instance == null) return;
        CoinGainAnimator.Instance.PlayCoinLoss(p, amount, TryGetDiscardPileScreenCenter(CardType.Loot));
    }

    internal void Network_MirrorLootState(PlayerData p, int plays, bool abilityReady, int rollBonus = 0, int attackBuff = 0, int damagePrevent = 0, int instanceCap = 0, int tempHealth = 0, int extraTurns = 0, int flags = 0)
    {
        if (p == null) return;
        p.tempHealthBonus = tempHealth;
        p.unlimitedLootPlays = (flags & 1) != 0;
        p.blankCardPending = (flags & 2) != 0;
        p.compostPending = (flags & 4) != 0 ? 1 : 0;
        p.crystalBallNumber = (flags >> 4) & 7;
        p.doubleLootStacks = (flags >> 8) & 3;
        p.mustAttackAny = (flags >> 10) & 7;
        p.mustAttackDeck = (flags >> 13) & 7;
        p.skipTurns = (flags >> 16) & 3;
        p.extraAttacksBadge = (flags >> 18) & 15;
        p.holyCardShield = (flags & (1 << 22)) != 0;
        p.attackedMonsterDiceMod = ((flags >> 23) & 15) - 8;
        p.bonusLootPlays = (flags >> 27) & 7; // Library Card
        p.lemonMishapActive = (flags & (1 << 30)) != 0; // Lemon Mishap
        p.mutantSpiderPending = (flags & (1 << 31)) != 0 ? 1 : 0; // Mutant Spider (bufo)
        p.damageReduceTo1 = (flags & 128) != 0;
        p.extraTurns = extraTurns & 0xFFFFF; // empaquetado: bit 20 = Get Out of Jail Card
        p.telepathyNumber = (extraTurns >> 21) & 7; // Telepathy for Dummies
        p.redCandleNumber = (extraTurns >> 24) & 7; // Red Candle
        p.siblingMarked = (extraTurns & (1 << 27)) != 0; // Sibling Rivalry
        p.siblingAttacking = (extraTurns & (1 << 28)) != 0;
        p.jailShield = (extraTurns & (1 << 20)) != 0;
        p.damagePrevention = damagePrevent;
        p.damageInstanceCap = instanceCap;
        p.tempRollBonus = rollBonus % 1000 - 500; // empaquetado: bufo de tirada + (próxima tirada de ataque) * 1000
        p.nextAttackRollMod = rollBonus / 1000 - 500;
        p.tempAttackBonus = attackBuff;
        p.lootPlaysRemaining = plays;
        p.characterAbilityReady = abilityReady;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    /// <summary>Declara una carta de Loot jugada: sale de la mano y entra como eslabón. Efectos y descarte, al resolver.</summary>
    private void DeclareLootPlay(PlayerData player, CardData card, TargetSelection selection)
    {
        bool free = _freeLootDeclare || (card != null && card == _admirationFreeCard); // Distant Admiration: no gasta la jugada de Loot
        if (card != null && card == _admirationFreeCard) _admirationFreeCard = null;
        if (!free)
        {
            SpendLootPlay(player);
            CountLootPlayForRooms(player); // Shadow of Famine
        }
        player.hand.Remove(card);

        // Una carta de Loot de un solo uso va al descarte en cuanto se lanza (aunque luego la cancelen): el vuelo al
        // descarte arranca ahora, junto con el eslabón, y no al terminar la cadena. Sus efectos se aplican al resolver.
        bool discardNow = card.isSingleUse;
        if (discardNow)
        {
            SuppressDiscardVisuals(card.cardType); // la pila no la muestra hasta que llegue el vuelo
            lootDiscard.Add(card);
            OnCardDiscarded?.Invoke(player, card);
        }
        OnCardPlayed?.Invoke(player, card); // dispara el vuelo mano -> descarte (local y observadores)

        var link = new ChainLink { kind = ChainLinkKind.Loot, owner = player, card = card, target = selection, label = card.cardName };
        link.resolve = () => ResolveLootLink(player, card, selection);
        link.onCancelled = () => { if (!discardNow) DiscardCancelledLoot(player, card); };
        PushChainLink(link);
    }

    /// <summary>Un Loot permanente cancelado en la cadena igual va al descarte (antes se perdía: no estaba en ninguna pila).</summary>
    private void DiscardCancelledLoot(PlayerData player, CardData card)
    {
        if (card == null) return;
        lootDiscard.Add(card);
        OnCardDiscarded?.Invoke(player, card);
    }

    private bool ResolveLootLink(PlayerData player, CardData card, TargetSelection selection)
    {
        // Objetivo monstruo que ya no está en juego (murió en la cadena) => sin efecto
        bool fizzled = selection != null && selection.targetType == TargetType.Monster && !IsMonsterInPlay(selection.targetMonsterCard);
        bool isTrinket = !card.isSingleUse && card.passiveTriggers != null && card.passiveTriggers.Count > 0; // sus efectos son disparadores pasivos, no efectos al jugarla
        if (!fizzled && !isTrinket && card.sourceScriptableObject != null)
        {
            // Blank Card: la copia se apila ANTES de ejecutar la original, así lo que la original dispare (Poker Chip en su ganancia)
            // queda encima y resuelve primero; la copia resuelve después (Poker Chip ya gastado: no la afecta)
            TryBlankCardCopy(player, card, selection);
            card.sourceScriptableObject.ExecuteEffects(player, this, selection);
        }

        // Lost Soul: al entrar en juego se convierte en un alma (deja de ser objeto)
        bool becomesSoul = !card.isSingleUse && card.sourceScriptableObject != null && card.sourceScriptableObject.effects != null && card.sourceScriptableObject.effects.Exists(e => e is LootBecomesSoulEffect);
        if (becomesSoul && SoulGainBlocked) { DenyHint("All Hallows' Eve: no se puede ganar el alma", player); DiscardCancelledLoot(player, card); } // Lost Soul: no puede volverse alma, va al descarte
        else if (becomesSoul)
        {
            card.cardType = CardType.Soul;
            AddSouls(player, 1, card);
            if (player.souls >= soulsToWin) DeclareWinner(player);
        }
        // Las de un solo uso ya fueron al descarte al lanzarse (DeclareLootPlay); solo las permanentes entran al tablero.
        else if (!card.isSingleUse)
        {
            GrantLootAsItem(player, card); // Trinket: pasa al tablero como objeto (pasivo o activo según la carta)
        }

        // Si el vuelo de la carta al descarte ya terminó (la cadena esperó), nadie reanudaría la
        // animación de monedas que quedó esperando al descarte.
        if (pendingCoinWaitForDiscard && _cardFlightsInProgress == 0)
        {
            ResolvePendingCoinGainAfterDiscard(card.cardType, null);
        }
        return !fizzled;
    }

    private bool IsMonsterInPlay(CardData monster)
    {
        if (monster == null) return false;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return true;
        foreach (var s in slots)
        {
            if (s != null && s.CurrentMonster == monster) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- Tirada de dado (eslabón base)

    /// <summary>
    /// Lanza un dado con 'sides' caras. Pausa el temporizador durante la animación si existe UI.
    /// Invoca el callback con el resultado FINAL (ya modificado por la cadena de respuestas).
    /// </summary>
    public void RollDice(int sides = 6, Action<int> onResult = null)
    {
        RollDice(sides, onResult, null);
    }

    /// <summary>'roller' es quien tira (se muestra en la cadena como dueño del eslabón de tirada).</summary>
    public void RollDice(int sides, Action<int> onResult, PlayerData roller)
    {
        bool isAttackRoll = _nextRollIsAttack; // lo marca quien lanza la tirada de ATAQUE (combate o jugador); cualquier otra tirada no cuenta
        _nextRollIsAttack = false;
        int category = NextRollCategory;
        NextRollCategory = -1;
        RollDiceInternal(sides, onResult, roller, isAttackRoll, category);
    }

    /// <summary>Color de la próxima tirada en la cadena (lo fija un efecto justo antes de RollDice; -1 = deducirlo de la carta que la origina).</summary>
    internal int NextRollCategory = -1;
    public const int RollCatPositive = 0, RollCatAttack = 1, RollCatNegative = 2, RollCatReward = 3;

    /// <summary>
    /// Tipo de una tirada que no es de ataque, según la carta que la origina: maldiciones y monstruos en juego (efectos de monstruo,
    /// eventos) = negativo; un monstruo que ya no está en juego (sus efectos al morir: recompensas) = recompensa; lo demás = positivo.
    /// </summary>
    private int InferRollCategory(CardData source)
    {
        if (source == null) return RollCatPositive;
        if (IsCurse(source) || source.hiddenCurse) return RollCatNegative;
        if (source.cardType == CardType.Monster || source.cardType == CardType.Boss)
            return IsMonsterInPlay(source) ? RollCatNegative : RollCatReward;
        return RollCatPositive;
    }

    // Tiradas lanzadas cuya animación aún no termina (su eslabón de tirada todavía no existe): la cadena espera para poder responder al resultado.
    private int _rollsInFlight;
    private int _turnSerial; // cuenta los turnos: los efectos "hasta el final del turno" no deben pasar al turno siguiente

    private void RollDiceInternal(int sides, Action<int> onResult, PlayerData roller, bool isAttackRoll, int category = -1)
    {
        sides = Mathf.Max(2, sides);
        int value = UnityEngine.Random.Range(1, sides + 1);
        if (DebugNextRoll > 0) { value = Mathf.Clamp(DebugNextRoll, 1, sides); DebugNextRoll = 0; } // menú de depuración: tirada forzada
        // La carta que origina la tirada se captura AHORA: cuando termina la animación el eslabón que la lanzó ya pudo haber salido de la cadena.
        CardData rollSource = Chain.CurrentLink != null ? (Chain.CurrentLink.kind == ChainLinkKind.Roll ? Chain.CurrentLink.sourceCard : Chain.CurrentLink.card) : null;
        if (TryMutantSpiderRoll(sides, value, onResult, roller, isAttackRoll, category, rollSource)) return; // Mutant Spider: 4 dados, su dueño elige

        // Tirada que no lanzó el jugador a propósito (recompensa o efecto de un monstruo, habitación, maldición): antes del dado
        // se muestra un momento la carta, para que se sepa para qué es (p.ej. entre la tirada de ataque y la de recompensa)
        if (!isAttackRoll && ShouldPreviewRollSource(rollSource) && !NetworkPrototypeHelper.IsRemoteClient && diceRollerUI != null
            && !(rollSource == _lastRollPreviewCard && GameClock.Now - _lastRollPreviewAt < 6f)) // varias tiradas seguidas de la misma carta (Gus, Key Master): solo la primera
        {
            _lastRollPreviewCard = rollSource;
            _lastRollPreviewAt = GameClock.Now;
            _rollsInFlight++; // la cadena y el combate ya esperan a esta tirada
            PauseTurnTimer();
            StartCoroutine(RollAfterSourcePreview(sides, value, onResult, roller, isAttackRoll, category, rollSource));
            return;
        }
        RollDiceContinue(sides, value, onResult, roller, isAttackRoll, category, rollSource);
    }

    private static bool ShouldPreviewRollSource(CardData c) =>
        c != null && (c.cardType == CardType.Monster || c.cardType == CardType.Boss || c.cardType == CardType.Room || c.hiddenCurse || IsCurse(c));

    /// <summary>Servidor → clientes: mostrar un momento la carta que origina la próxima tirada (cardId).</summary>
    public event Action<int> OnRollSourcePreview;
    private const float RollSourcePreviewSeconds = 1.2f;
    private CardData _lastRollPreviewCard;
    private float _lastRollPreviewAt = -10f;

    private IEnumerator RollAfterSourcePreview(int sides, int value, Action<int> onResult, PlayerData roller, bool isAttackRoll, int category, CardData rollSource)
    {
        OnRollSourcePreview?.Invoke(rollSource.cardId);
        ShowRollSourcePreviewLocal(rollSource);
        yield return new WaitForSeconds(RollSourcePreviewSeconds + 0.2f);
        ResumeTurnTimer();
        _rollsInFlight = Mathf.Max(0, _rollsInFlight - 1);
        RollDiceContinue(sides, value, onResult, roller, isAttackRoll, category, rollSource);
    }

    /// <summary>Cada proceso: muestra la carta que origina una tirada y la cierra sola enseguida.</summary>
    internal void ShowRollSourcePreviewLocal(CardData card)
    {
        if (card == null) return;
        if (card.cardType == CardType.Room) { if (RoomUI.Instance != null) RoomUI.Instance.ShowPreview(card, RollSourcePreviewSeconds); return; }
        if (CardPreviewUI.Instance == null || CardPreviewUI.LocalPanelOpen) return;
        CardPreviewUI.Instance.ShowCardData(card);
        StartCoroutine(HideRollSourcePreview(card));
    }

    private IEnumerator HideRollSourcePreview(CardData card)
    {
        yield return new WaitForSeconds(RollSourcePreviewSeconds);
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.LastShownData == card) CardPreviewUI.Instance.HidePreview();
    }

    private void RollDiceContinue(int sides, int value, Action<int> onResult, PlayerData roller, bool isAttackRoll, int category, CardData rollSource)
    {

        // Avisar el resultado (dispara el mirror de red hacia los demás clientes, ver
        // NetworkGameBridge.Server_OnDiceRolled) ANTES de reproducir la animación local, para que
        // todos animen a la vez hacia el mismo valor ya determinado.
        OnDiceRolled?.Invoke(value);

        if (diceRollerUI != null)
        {
            PauseTurnTimer();
            _rollsInFlight++;
            diceRollerUI.RollDice(sides, (_) =>
            {
                ResumeTurnTimer();
                try { PushRollLink(sides, value, roller, onResult, isAttackRoll, rollSource, category); }
                finally { _rollsInFlight = Mathf.Max(0, _rollsInFlight - 1); }
            }, value);
        }
        else
        {
            PushRollLink(sides, value, roller, onResult, isAttackRoll, rollSource, category);
        }
    }

    private void PushRollLink(int sides, int value, PlayerData roller, Action<int> onResult, bool attackRoll = false, CardData rollSource = null, int category = -1)
    {
        var link = new ChainLink { kind = ChainLinkKind.Roll, owner = roller, sides = sides, rollValue = value };
        link.label = $"Tirada: {value}";
        int rollSerial = ++_rollSerial; // Crystal Ball: solo cuentan las tiradas hechas después de elegir el número
        // ¿Para qué es la tirada? Ataque en combate = el monstruo; si no, la carta cuyo eslabón se está resolviendo (objeto, loot, habitación...)
        if (attackRoll && isInCombat && combatSlot != null && combatSlot.CurrentMonster != null) link.sourceCard = combatSlot.CurrentMonster;
        else if (rollSource != null) link.sourceCard = rollSource;
        else if (Chain.CurrentLink != null) link.sourceCard = Chain.CurrentLink.kind == ChainLinkKind.Roll ? Chain.CurrentLink.sourceCard : Chain.CurrentLink.card;
        link.rollCategory = attackRoll ? RollCatAttack : category >= 0 ? category : InferRollCategory(link.sourceCard);
        // Tirada de ataque contra un monstruo: si ese monstruo muere ANTES de resolverse la tirada, el resultado se anula (no hace nada)
        var attackTarget = attackRoll && isInCombat && combatSlot != null ? combatSlot.CurrentMonster : null;
        link.resolve = () =>
        {
            if (attackTarget != null && (combatSlot == null || !combatSlot.HasMonster() || combatSlot.CurrentMonster != attackTarget || IsMonsterDying(attackTarget)))
            {
                link.label = "Tirada anulada (el monstruo ya murió)";
                link.fizzleAsCancelled = true; // se ve como cancelada (X roja y temblor), igual que con Butter Bean
                onResult?.Invoke(link.rollValue); // el combate ve que el monstruo ya no está y termina sin aplicar el resultado
                return false; // anulada: no dispara efectos de "cada vez que un jugador tire..."
            }
            // Los monstruos visibles AL TIRAR son los que reaccionan, aunque esta misma tirada mate a alguno (p.ej. Holy Keeper Head muere con un 4)
            var visibleAtRoll = NetworkPrototypeHelper.IsRemoteClient ? null : VisibleMonsters();
            _lastResolvedRoll = link.rollValue; // Dinga: el último dado tirado
            onResult?.Invoke(link.rollValue);
            if (!NetworkPrototypeHelper.IsRemoteClient) CheckCrystalBall(rollSerial, link.rollValue);
            if (!NetworkPrototypeHelper.IsRemoteClient) CheckRedCandle(rollSerial, link.rollValue, attackTarget != null); // Red Candle (tirada de ataque a un monstruo: después del golpe)
            // Monstruos con efecto global (Holy Keeper Head, Cursed Gaper, Daddy Long Legs): reaccionan al resultado FINAL de la tirada,
            // pero DESPUÉS de resolverla (en combate, tras aplicar el daño)
            if (!NetworkPrototypeHelper.IsRemoteClient) StartCoroutine(FireRollGlobalsAfterResolution(roller, link.rollValue, attackRoll, visibleAtRoll, attackTarget));
            return true;
        };
        // Tirada de ATAQUE del jugador en combate: sus Trinkets (Curved Horn...) apilan su efecto encima de la tirada, antes de que resuelva
        BeginChainBatch();
        try
        {
            // Bufos que ya tenía ANTES de tirar (The Empress "+1 a las tiradas", Bum-Bo! "+2 a tu primera tirada de ataque"):
            // no se pueden cancelar, así que se suman al instante (sin eslabón propio). Lo que se juegue DURANTE la tirada sí va por la cadena.
            int preBuff = 0;
            if (roller != null && roller.tempRollBuffs != null) foreach (var buff in roller.tempRollBuffs) preBuff += buff.Value;
            preBuff += TakeInstantRollBuffs(roller, attackRoll); // Bum-Bo! (tirada de ataque), Cancer (cualquier tirada)
            if (attackRoll) preBuff += BrokeAttackRollBonus(roller); // Empty Vessel con 0¢
            if (attackRoll && !NetworkPrototypeHelper.IsRemoteClient) preBuff += TakeNextAttackRollMod(roller); // Parabite / Round Worm / Polycephalus
            link.rollPreBuff = preBuff;
            if (preBuff != 0)
            {
                link.rollValue = Mathf.Clamp(link.rollValue + preBuff, 1, Mathf.Max(1, sides));
                link.label = $"Tirada: {link.rollValue} ({value}{(preBuff > 0 ? "+" : "")}{preBuff} de bufos)";
            }
            PushChainLink(link);
            if (Chain.IsResolving) Chain.RequestWindowReopen(); // tirada lanzada en plena resolución: se puede responder al resultado antes de seguir
            if (attackRoll) FireTrigger(TriggerEvent.OnAttackRoll, roller);
            // "Cada vez que un jugador fuera a tirar un N" (Dad's Lost Coin): entra encima de la tirada, antes de que se resuelva
            if (!NetworkPrototypeHelper.IsRemoteClient)
                foreach (var p in PlayersInTurnOrder())
                    if (p != null) FireTrigger(TriggerEvent.OnRollMade, p, new TriggerContext { amount = value, roller = roller, isAttackRoll = attackRoll });
            TrackSameRollTwice(roller, link.rollValue); // Fruitcake
            FireLemonMishap(link.rollValue, attackRoll); // Lemon Mishap
            FireIsaacsBlessing(link); // Isaac's Blessing: un 1 o un 6 se puede re-tirar
            FirePhd(link, roller, attackRoll); // P.H.D.: +1 / -1 a sus tiradas que no son de ataque
            CheckTelepathy(link, roller, rollSerial); // Telepathy for Dummies: su próxima tirada del turno
        }
        finally { EndChainBatch(); }
    }

    /// <summary>
    /// Una tirada pendiente cambió de valor (The Magician, +/-N, re-tirada): si ahora es un número que dispara "fuera a tirar un N"
    /// (Dad's Lost Coin), esos efectos entran en la cadena encima de lo que se esté resolviendo.
    /// </summary>
    internal void FireRollValueChanged(ChainLink l)
    {
        if (l == null || NetworkPrototypeHelper.IsRemoteClient || l.state != ChainLinkState.Pending) return;
        var roller = l.owner ?? GetCurrentPlayer();
        foreach (var p in PlayersInTurnOrder())
            if (p != null) FireTrigger(TriggerEvent.OnRollMade, p, new TriggerContext { amount = l.rollValue, roller = roller });
    }

    internal const int ChoiceSetRollPick = 23; // varias tiradas en la cadena (Gus): ¿a cuál afecta el efecto? (6 bits por tirada: valor | jugador << 3)

    /// <summary>
    /// Elige la tirada pendiente (debajo del eslabón que se resuelve) a la que afecta un efecto. Una sola: esa. Varias: elige 'chooser'
    /// (por defecto el dueño del eslabón que se resuelve). Devuelve false si no hay ninguna que cumpla 'filter'.
    /// </summary>
    internal bool PickRollLink(PlayerData chooser, Func<ChainLink, bool> filter, Action<ChainLink> then)
    {
        var list = Chain.PendingRollLinksBelow(Chain.CurrentLink);
        if (filter != null) list = list.FindAll(l => filter(l));
        if (list.Count == 0) return false;
        if (_preferredRollLinkId >= 0)
        {
            // Se eligió la tirada al jugar la carta / activar el objeto
            var pref = list.Find(l => l.id == _preferredRollLinkId);
            _preferredRollLinkId = -1;
            if (pref != null) { then?.Invoke(pref); return true; }
        }
        if (chooser == null) chooser = Chain.CurrentLink != null && Chain.CurrentLink.owner != null ? Chain.CurrentLink.owner : GetCurrentPlayer();
        if (list.Count == 1 || chooser == null || NetworkPrototypeHelper.IsRemoteClient) { then?.Invoke(list[0]); return true; }
        if (list.Count > 5) list = list.GetRange(0, 5);
        int mask = 0;
        for (int i = 0; i < list.Count; i++)
        {
            int who = players != null ? players.IndexOf(list[i].owner ?? GetCurrentPlayer()) : 0;
            int code = Mathf.Clamp(list[i].rollValue, 1, 7) | (Mathf.Clamp(who, 0, 7) << 3);
            mask |= code << (6 * i);
        }
        BeginChoice(chooser, ChoiceSetRollPick, mask, idx =>
        {
            var l = idx >= 0 && idx < list.Count ? list[idx] : list[0]; // sin elegir a tiempo: la más reciente
            if (l != null && l.state == ChainLinkState.Pending) then?.Invoke(l);
        });
        return true;
    }

    /// <summary>Suma/resta 'delta' a la tirada en curso (efecto de un objeto, al resolver). Con varias tiradas en la cadena, se elige cuál.</summary>
    private int _preferredRollLinkId = -1;

    /// <summary>Efectos de tirada: la tirada (eslabón) elegida al jugarlos; PickRollLink la usa sin preguntar.</summary>
    internal void SetPreferredRollTarget(TargetSelection t)
    {
        _preferredRollLinkId = t != null && t.targetType == TargetType.ChainLink ? t.targetLinkId : -1;
    }

    /// <summary>¿Hay 2 o más tiradas pendientes en la cadena, en una ventana de respuesta? (los efectos de tirada eligen cuál al jugarse)</summary>
    public bool HasSeveralRollsToTarget()
    {
        if (!Chain.IsWindowOpen || Chain.CurrentLink != null) return false;
        int n = 0;
        foreach (var l in Chain.Links) if (l != null && l.kind == ChainLinkKind.Roll && l.state == ChainLinkState.Pending && ++n >= 2) return true;
        return false;
    }

    public bool ModifyCurrentRoll(int delta) => PickRollLink(null, null, l => ApplyRollDelta(l, delta));

    private void ApplyRollDelta(ChainLink l, int delta)
    {
        if (l == null) return;
        l.rollValue = Mathf.Clamp(l.rollValue + delta, 1, Mathf.Max(1, l.sides)); // una tirada nunca pasa del máximo del dado (ni baja de 1)
        l.label = $"Tirada: {l.rollValue}";
        OnChainRollChanged?.Invoke(l.id, l.rollValue, false);
        FireRollValueChanged(l);
    }

    /// <summary>+delta a una tirada pendiente SOLO si es de 'who' (p.ej. The Empress jugada como respuesta a su tirada).</summary>
    public bool ModifyCurrentRollOf(PlayerData who, int delta)
    {
        if (who == null) return false;
        return PickRollLink(null, l => (l.owner ?? GetCurrentPlayer()) == who, l => ApplyRollDelta(l, delta)); // tirada sin dueño declarado: es del jugador activo
    }

    /// <summary>Vuelve a tirar la tirada en curso (D6, al resolver). Con varias tiradas en la cadena, se elige cuál.</summary>
    public bool RerollCurrentRoll() => PickRollLink(null, null, l => RerollRollLink(l));

    /// <summary>Vuelve a tirar una tirada concreta que aún no se resolvió (Dad's Lost Coin la captura antes de preguntar).</summary>
    public bool RerollRollLink(ChainLink l)
    {
        if (l == null || l.state != ChainLinkState.Pending) return false;
        int raw = UnityEngine.Random.Range(1, l.sides + 1);
        if (DebugNextRoll > 0) { raw = Mathf.Clamp(DebugNextRoll, 1, l.sides); DebugNextRoll = 0; } // menú de depuración
        // Los bufos que ya tenía al tirar (Meat!, Empty Vessel, The Empress...) siguen aplicando a la nueva tirada
        l.rollValue = Mathf.Clamp(raw + l.rollPreBuff, 1, Mathf.Max(1, l.sides));
        l.label = l.rollPreBuff != 0 ? $"Tirada: {l.rollValue} ({raw}{(l.rollPreBuff > 0 ? "+" : "")}{l.rollPreBuff} de bufos)" : $"Tirada: {l.rollValue}";
        OnChainRollChanged?.Invoke(l.id, l.rollValue, true);
        FireRollValueChanged(l);
        // Esperar la animación del dado antes de resolver el siguiente eslabón (si no, la tirada se aplicaba
        // -daño al monstruo incluido- antes de que se viera el nuevo resultado)
        Chain.AddResolutionDelay(diceRollerUI != null ? diceRollerUI.EstimatedDuration : 0f);
        Chain.RequestWindowReopen(); // se puede responder al nuevo resultado (p.ej. Book of Belial +1) antes de aplicarlo
        FireIsaacsBlessing(l); // Isaac's Blessing: la nueva tirada también puede re-tirarse si sale 1 o 6
        return true;
    }

    /// <summary>Cancela el eslabón 'linkId' (efecto de una carta de cancelar, al resolver).</summary>
    public bool CancelChainLink(int linkId, ChainLinkKind[] allowedKinds)
    {
        return Chain.Cancel(linkId, Chain.CurrentLink, allowedKinds);
    }

    /// <summary>Reproduce en pantalla la animación del dado terminando en 'value' (reroll). Sin callback.</summary>
    /// <summary>Duración aproximada de la animación del dado (0 si no hay).</summary>
    public float DiceAnimationSeconds => diceRollerUI != null ? diceRollerUI.EstimatedDuration : 0f;

    /// <summary>¿Hay una tirada de dado en curso o a punto de empezar en este proceso?</summary>
    public bool IsDiceRolling => diceRollerUI != null && diceRollerUI.IsRolling;

    public void PlayDiceAnimation(int sides, int value)
    {
        if (diceRollerUI != null) diceRollerUI.RollDice(sides, null, value);
    }

    // --- Mirrors de red: los clientes no dirigen la cadena, solo reflejan su estado ---
    internal void Network_MirrorChainLinkAdded(ChainLink link, int position) { Chain.MirrorAdd(link, position); }
    internal void Network_MirrorChainWindow(bool open, float seconds) { Chain.MirrorWindow(open, seconds); }
    internal void Network_MirrorChainLinkCancelled(int id) { Chain.MirrorCancelled(id); }
    internal void Network_MirrorChainLinkResolving(int id) { Chain.MirrorResolving(id); }
    internal void Network_MirrorChainLinkResolved(int id, ChainLinkState state) { Chain.MirrorResolved(id, state); }
    internal void Network_MirrorChainClosed() { Chain.MirrorClosed(); }
    internal void Network_MirrorChainRollChanged(int id, int newValue, bool wasReroll)
    {
        var l = Chain.FindLink(id);
        if (l != null) { l.rollValue = newValue; l.label = $"Tirada: {newValue}"; }
        OnChainRollChanged?.Invoke(id, newValue, wasReroll);
    }

    /// <summary>
    /// Selección de objetivo unificada: si se permite ChainLink (cartas de cancelar) se elige un
    /// eslabón en la vista de la cadena; si no, el TargetingManager de siempre.
    /// </summary>
    public bool BeginTargetSelection(HashSet<TargetType> allowed, Action<TargetSelection> onChosen)
    {
        var kinds = _linkSelectionKinds; // No!: solo habilidades de objetos (las cartas de Loot no se resaltan ni se pueden elegir)
        _linkSelectionKinds = null;
        if (allowed != null && allowed.Contains(TargetType.ChainLink))
        {
            if (ChainUI.Instance == null) return false;
            ChainUI.Instance.BeginLinkSelection(linkId => onChosen?.Invoke(TargetSelection.ForChainLink(linkId)), kinds);
            return true;
        }
        int exclude = _excludeSelfTargetIdx;
        _excludeSelfTargetIdx = -1;
        if (TargetingManager.Instance == null) return false;
        if (exclude >= 0) TargetingManager.Instance.WorldTargetFilter = w => w == null || w.targetType != TargetType.Player || w.playerIndex != exclude;
        TargetingManager.Instance.BeginTargeting(allowed, onChosen);
        return true;
    }
    #endregion

    /// <summary>
    /// Inicia el flujo de "atacar el tope del mazo de Monstruos": revela la carta superior y pide elegir un slot para colocarla encima.
    /// El combate comenzará contra ese monstruo overlay.
    /// </summary>
    /// <summary>
    /// showLocalUI: false cuando esta llamada corre en el SERVIDOR en nombre de un cliente
    /// remoto (ver NetworkGameBridge.RequestAttackDeckTopServerRpc) — en ese caso el mensaje
    /// persistente + overlay de selección NO deben aparecer en la pantalla del servidor/host,
    /// solo en la del jugador que realmente está eligiendo el slot (eso lo maneja el cliente
    /// remoto por su cuenta vía ApplyRemoteDeckOverlayPending).
    /// </summary>
    public bool BeginAttackDeckTop(PlayerData player, bool showLocalUI = true)
    {
        if (player == null) return false;
        // Validar que puede atacar
        if (!CanPerformAction(player, "Attack"))
        {
            Debug.LogWarning("[GameManager] No puedes atacar en este momento");
            if (!showLocalUI && GetCurrentPhase() == GamePhase.Action) PlayDeniedFor(player); // cliente remoto: el buzz suena en su equipo
            return false;
        }
        if (awaitingDeckOverlayPlacement)
        {
            Debug.LogWarning("[GameManager] Ya estás colocando un monstruo del mazo");
            return false;
        }
        if (ForcedAttackBlocks(player) && DeckOnlyAttacks(player) <= 0) { DenyHint(ForcedAttackHint, player); return false; } // Monster Manual
        if (TryInnerEyeBeforeAttack(player)) return false; // Blessing of the Inner Eye: primero mira el mazo; el ataque se declara al volver a atacar

        // Revelar y tomar la carta superior del mazo de Monstruos
        CardData top = DrawRawMonster(); // puede ser un evento/maldición: se coloca sobre un espacio, hace su efecto y se va
        if (top == null)
        {
            Debug.LogWarning("[GameManager] El mazo de Monstruos está vacío");
            return false;
        }

        pendingDeckOverlayMonster = top;
        pendingDeckOverlayPlayer = player;
        awaitingDeckOverlayPlacement = true;

        if (showLocalUI)
        {
            // Mensaje persistente + overlay de selección
            if (turnAnnouncerUI != null)
            {
                turnAnnouncerUI.ShowPersistentMessage("Elige un slot de monstruo para colocar encima");
            }
            SetSelectionOverlay(true);
            PauseTurnTimer();
        }

        return true;
    }

    public bool IsAwaitingDeckOverlayPlacement()
    {
        return awaitingDeckOverlayPlacement && pendingDeckOverlayMonster != null && pendingDeckOverlayPlayer != null;
    }

    internal CardData GetPendingDeckOverlayMonster() => pendingDeckOverlayMonster;

    /// <summary>
    /// Reproduce en un cliente remoto el mismo estado + UI que BeginAttackDeckTop(showLocalUI:true)
    /// habría mostrado localmente si el jugador fuera el host — monsterCard/player ya vienen
    /// resueltos desde el cardId que mandó el servidor.
    /// </summary>
    internal void ApplyRemoteDeckOverlayPending(CardData monsterCard, PlayerData player)
    {
        if (monsterCard == null || player == null) return;
        pendingDeckOverlayMonster = monsterCard;
        pendingDeckOverlayPlayer = player;
        awaitingDeckOverlayPlacement = true;

        if (turnAnnouncerUI != null)
        {
            turnAnnouncerUI.ShowPersistentMessage("Elige un slot de monstruo para colocar encima");
        }
        SetSelectionOverlay(true);
        PauseTurnTimer();
    }

    /// <summary>
    /// Limpia el estado local de "eligiendo slot" SIN colocar nada (a diferencia de
    /// ConfirmDeckOverlayPlacement) — usado en el cliente remoto justo después de mandar su
    /// elección al servidor vía SubmitDeckOverlaySlotServerRpc: la colocación real (y el
    /// combate que sigue) la resuelve el servidor, y su resultado llega por los mirrors ya
    /// existentes (CombatStartedClientRpc, MonsterSlotsSnapshotClientRpc, etc.).
    /// </summary>
    internal void ClearLocalDeckOverlayPendingUIOnly()
    {
        awaitingDeckOverlayPlacement = false;
        pendingDeckOverlayPlayer = null;
        pendingDeckOverlayMonster = null;
        SetSelectionOverlay(false);
        if (turnAnnouncerUI != null)
        {
            turnAnnouncerUI.HideMessage();
        }
        ResumeTurnTimer();
    }

    /// <summary>
    /// Confirmación al hacer clic en un slot: coloca el overlay, muestra preview y empieza el combate contra ese monstruo.
    /// </summary>
    public void ConfirmDeckOverlayPlacement(MonsterSlot slot)
    {
        if (!IsAwaitingDeckOverlayPlacement() || slot == null || slot.IsSpecialSlot) return; // Gus: hay que elegir un espacio de monstruo

        // Colocar overlay visual y lógico. MonsterSlotManager.PlaceOverlayMonster ya notifica
        // OnMonsterSlotContentChanged por su cuenta (igual que DefeatMonster), así que no hace
        // falta repetirlo acá.
        if (MonsterSlotManager.Instance != null)
        {
            MonsterSlotManager.Instance.PlaceOverlayMonster(slot, pendingDeckOverlayMonster);
        }
        else
        {
            Debug.LogError("[GameManager] No hay MonsterSlotManager para colocar overlay");
        }

        // Limpiar estado de selección
        var placedCard = pendingDeckOverlayMonster;
        awaitingDeckOverlayPlacement = false;
        var player = pendingDeckOverlayPlayer;
        pendingDeckOverlayPlayer = null;
        pendingDeckOverlayMonster = null;
        SetSelectionOverlay(false);
        if (turnAnnouncerUI != null)
        {
            turnAnnouncerUI.HideMessage();
        }
        ResumeTurnTimer();

        // Eventos/maldiciones: primero se colocan, luego hacen su efecto y al terminar se van (sin combate)
        if (placedCard != null && placedCard.monsterKind != MonsterKind.Normal && !NetworkPrototypeHelper.IsRemoteClient)
        {
            awaitingDeckOverlayPlacement = true; // bloquea otro ataque al mazo mientras se resuelve el evento
            pendingDeckOverlayPlayer = player;
            ConsumeAttack(player, true); // revelar el evento gasta el ataque
            ResolvePlacedSpecial(slot, placedCard, player, true, true);
            return;
        }

        // Angelic Intervention: ya colocado, el jugador activo puede cancelar el ataque (el ataque se gasta igual)
        if (placedCard != null && player != null && !NetworkPrototypeHelper.IsRemoteClient
            && currentRoom != null && currentRoom.roomPassive == RoomPassive.MayCancelDeckAttack)
        {
            StartCoroutine(AngelicInterventionRoutine(player, slot, placedCard));
            return;
        }

        // Mostrar preview del monstruo overlay brevemente antes de iniciar combate
        if (CardPreviewUI.Instance != null)
        {
            CardPreviewUI.Instance.ShowMonster(slot);
        }

        // Esperar a que termine la animación de spawn (aproximadamente 0.5s) + tiempo para ver preview
        StartCoroutine(DelayedCombatStart(player, slot, 1.2f));
    }

    internal const int KindAngelicCancel = 68; // Angelic Intervention: ¿cancelar el ataque al monstruo recién colocado?

    private System.Collections.IEnumerator AngelicInterventionRoutine(PlayerData player, MonsterSlot slot, CardData placed)
    {
        yield return new WaitForSeconds(0.6f); // termina la animación de aparición
        bool answered = false, cancel = false;
        BeginCardDecision(player, placed, yes => { cancel = yes; answered = true; }, KindAngelicCancel);
        while (!answered) yield return null;
        if (cancel)
        {
            ConsumeAttack(player, true); // el ataque se cancela, pero se gastó
            ShowLocalHint("Angelic Intervention: ataque cancelado");
            Debug.Log($"[Rooms][DIAG] Angelic Intervention: {player.playerName} canceló el ataque a {placed.cardName}");
            yield break;
        }
        StartCoroutine(DelayedCombatStart(player, slot, 0.2f));
    }

    private System.Collections.IEnumerator DelayedCombatStart(PlayerData player, MonsterSlot slot, float delay)
    {
        yield return new WaitForSeconds(delay);

        // Cerrar preview automáticamente antes de iniciar combate
        if (CardPreviewUI.Instance != null)
        {
            CardPreviewUI.Instance.HidePreview();
        }

        // Iniciar combate contra el slot (esto consumirá el ataque restante del jugador)
        _combatIsDeckAttack = true;
        bool started;
        try { started = BeginCombat(player, slot); }
        finally { _combatIsDeckAttack = false; }
        if (started)
        {
            // Lanzar inmediatamente la primera tirada de dado
            RequestCombatRollNext(slot);
        }
    }

    /// <summary>
    /// Roba una carta de un mazo específico
    /// </summary>
    public CardData DrawCard(DeckType deckType, PlayerData player = null)
    {
        if (deckType == DeckType.Loot && player != null) TryCompostSwap(); // Compost: este looteo sale de la cima del descarte de Loot
        List<CardData> deck = GetDeck(deckType);
        
        if (deck.Count == 0)
        {
            Debug.LogWarning($"[GameManager] {deckType} deck is empty!");
            // TODO: Mezclar pila de descarte de vuelta al mazo
            return null;
        }

        // Robar la carta de la cima: Loot/Monstruo = índice 0; Tesoro = el final (igual que DrawTopTreasure de la tienda)
        int topIndex = deckType == DeckType.Treasure ? deck.Count - 1 : 0;
        CardData drawnCard = deck[topIndex];
        deck.RemoveAt(topIndex);
        if (deckType == DeckType.Treasure) ResetItemForPlay(drawnCard);
        
        // Si es para un jugador, agregarlo a su mano
        if (player != null)
        {
            player.hand.Add(drawnCard);
            OnCardDrawn?.Invoke(player, drawnCard);
            
            // Debug.Log($"[GameManager] {player.playerName} drew: {drawnCard.cardName}");
        }
        
        return drawnCard;
    }

    /// <summary>
    /// Descarta una carta de la mano del jugador
    /// </summary>
    /// <summary>true solo mientras DiscardCard avisa del descarte: la mano anima el vuelo aunque la carta no sea de un solo uso.</summary>
    public bool DiscardingFromHand { get; private set; }

    public void DiscardCard(PlayerData player, CardData card)
    {
        if (!player.hand.Contains(card))
        {
            Debug.LogWarning($"[GameManager] Card not in player's hand!");
            return;
        }

        player.hand.Remove(card);
        
        // Agregar a la pila de descarte correspondiente
        List<CardData> discardPile = GetDiscardPile(card.cardType);
        // Si es Loot desde la mano, suprimir visuals para que la pila se actualice cuando llegue la animación
        if (card.cardType == CardType.Loot)
        {
            SuppressDiscardVisuals(card.cardType);
        }
        discardPile.Add(card);
        
        DiscardingFromHand = true; // un Trinket (no de un solo uso) descartado de la mano también vuela al descarte
        try { OnCardDiscarded?.Invoke(player, card); } finally { DiscardingFromHand = false; }
        
        // Debug.Log($"[GameManager] {player.playerName} discarded: {card.cardName}");
    }

    /// <summary>
    /// Juega una carta desde la mano
    /// </summary>
    public bool PlayCard(PlayerData player, CardData card)
    {
        // Loot: entra en la cadena (se puede jugar fuera de turno respondiendo, con la habilidad del personaje)
        if (card != null && card.cardType == CardType.Loot)
        {
            if (!player.hand.Contains(card))
            {
                Debug.LogWarning("[GameManager] Card not in player's hand!");
                return false;
            }
            if (!CanPlayLootCard(player, card))
            {
                Debug.LogWarning($"[GameManager] {player.playerName} no puede jugar Loot ahora (turno/fase, jugadas o habilidad del personaje)");
                return false;
            }
            DeclareLootPlay(player, card, null);
            return true;
        }

        // Validar que es el turno del jugador
        if (players[currentPlayerIndex] != player)
        {
            Debug.LogWarning($"[GameManager] Not {player.playerName}'s turn!");
            return false;
        }

        // Validar fase correcta
        if (currentPhase != GamePhase.Action)
        {
            Debug.LogWarning($"[GameManager] Cannot play cards during {currentPhase} phase!");
            return false;
        }

        if (!player.hand.Contains(card))
        {
            Debug.LogWarning($"[GameManager] Card not in player's hand!");
            return false;
        }

        // Procesar según tipo de carta
        bool success = ProcessCardPlay(player, card);
        
        if (success)
        {
            player.hand.Remove(card);
            OnCardPlayed?.Invoke(player, card);
            // Debug.Log($"[GameManager] {player.playerName} played: {card.cardName}");
        }
        
        return success;
    }

    /// <summary>
    /// Inspecciona los efectos de la carta y determina si alguno requiere selección de objetivo.
    /// Usado tanto por el flujo local (RequestPlayCard) como por el flujo en red, donde el
    /// servidor necesita saber esto ANTES de decidir si puede resolver la jugada de una vez o
    /// si debe pedirle al cliente dueño de la carta que elija el objetivo en su propia pantalla.
    /// </summary>
    internal bool CardEffectsRequireTarget(CardData card, out HashSet<TargetType> allowed)
    {
        allowed = new HashSet<TargetType>();
        bool requiresTarget = false;
        var so = card?.sourceScriptableObject;
        if (so != null && so.effects != null)
        {
            foreach (var e in so.effects)
            {
                if (e == null) continue;
                if (e.RequiresTarget)
                {
                    requiresTarget = true;
                    foreach (var t in e.AllowedTargets) allowed.Add(t);
                }
            }
        }
        return requiresTarget;
    }

    /// <summary>
    /// Flujo para jugar una carta desde la UI: si requiere objetivo, inicia selección y resuelve al elegir.
    /// </summary>
    public void RequestPlayCard(PlayerData player, CardData card)
    {
        if (player == null || card == null) return;

        // Validaciones básicas
        // Validaciones básicas (Loot: turno/fase/jugadas/habilidad del personaje, o respondiendo en una ventana)
        if (card.cardType == CardType.Loot)
        {
            if (!CanPlayLootCard(player, card))
            {
                Debug.LogWarning($"[GameManager] {player.playerName} no puede jugar Loot ahora");
                return;
            }
        }
        else
        {
            if (players[currentPlayerIndex] != player)
            {
                Debug.LogWarning($"[GameManager] No es el turno de {player.playerName}");
                return;
            }
            if (currentPhase != GamePhase.Action)
            {
                Debug.LogWarning($"[GameManager] No se pueden jugar cartas en fase {currentPhase}");
                return;
            }
        }
        if (!player.hand.Contains(card))
        {
            Debug.LogWarning("[GameManager] La carta no está en la mano del jugador");
            return;
        }

        // Determinar si algún efecto requiere objetivo
        bool requiresTarget = CardEffectsRequireTarget(card, out var allowed);
        if (requiresTarget && allowed.Contains(TargetType.ChainLink) && !HasChainLinkTargets())
        {
            Debug.LogWarning($"[GameManager] {card.cardName} apunta a un eslabón de la cadena, pero no hay ninguno que cancelar ahora.");
            return;
        }

        if (!requiresTarget)
        {
            // Jugar inmediatamente (sin objetivo)
            PlayCard(player, card);

            // Cerrar preview después de jugar la carta. SOLO si el que jugó soy YO (el jugador
            // local): PlayCard ya disparó OnCardPlayed de forma síncrona, y en red eso puede
            // haber abierto (vía Server_OnCardPlayedGeneric -> ShowCardUsedAnnounce) el aviso
            // grande de "carta usada" para MOSTRÁRSELO a este mismo proceso (p.ej. el host
            // viendo lo que jugó el guest). Si player no es el jugador local y ocultamos acá de
            // todas formas, se apaga ese aviso a los pocos milisegundos de haberse abierto —
            // pero como HidePreview() mata el tween de aparición (DOScale hacia Vector3.one) casi
            // instantáneamente, el "safety fallback" de ShowCardData (que fuerza localScale a
            // Vector3.one si el tween no llegó a completarse) termina forzando el preview a
            // visible más tarde, cuando isShowing ya quedó en false — así nada vuelve a
            // ocultarlo nunca. Por eso este HidePreview() debe aplicar solo a la propia preview
            // de selección de MI mano, no a un aviso ajeno que se abrió como efecto colateral.
            if (CardPreviewUI.Instance != null && IsLocalPlayer(player))
            {
                CardPreviewUI.Instance.HidePreview();
            }
            return;
        }

        // Iniciar modo targeting
        if (TargetingManager.Instance == null)
        {
            Debug.LogError("[GameManager] No hay TargetingManager en escena para seleccionar objetivo");
            return;
        }

        // Debug.Log("[GameManager] Esta carta requiere objetivo. Iniciando selección...");
        OnTargetingStarted?.Invoke(player, card);
        SetLinkSelectionSource(card);
        SetSelfTargetExclusion(player != null ? player.playerId : -1, card);
        BeginTargetSelection(allowed, (selection) =>
        {
            // Ejecutar efectos con el objetivo seleccionado y finalizar el juego de carta
            ResolvePlayCardWithTarget(player, card, selection);

            // Cerrar preview después de resolver con objetivo (mismo motivo que arriba: solo si
            // el que jugó soy yo).
            if (CardPreviewUI.Instance != null && IsLocalPlayer(player))
            {
                CardPreviewUI.Instance.HidePreview();
            }
        });
    }

    /// <summary>
    /// True si player es "el jugador de esta pantalla": en modo no-networked, o si es el
    /// propio host jugando localmente, siempre true (no hay concepto de LocalPlayerIndex). En
    /// red, solo true si coincide con NetworkGameBridge.Instance.LocalPlayerIndex.
    /// </summary>
    private bool IsLocalPlayer(PlayerData player)
    {
        if (NetworkGameBridge.Instance == null || NetworkGameBridge.Instance.LocalPlayerIndex < 0) return true;
        return player != null && player.playerId == NetworkGameBridge.Instance.LocalPlayerIndex;
    }

    internal void ResolvePlayCardWithTarget(PlayerData player, CardData card, TargetSelection selection)
    {
        // Loot con objetivo ya elegido: se declara como eslabón (efectos y descarte, al resolver)
        if (card.cardType == CardType.Loot)
        {
            if (!player.hand.Contains(card) || !CanPlayLootCard(player, card)) return;
            DeclareLootPlay(player, card, selection);
            return;
        }

        if (card.sourceScriptableObject != null)
        {
            card.sourceScriptableObject.ExecuteEffects(player, this, selection);
        }

        // Mover la carta desde la mano a su destino (descartar si single-use)
        player.hand.Remove(card);
        if (card.cardType == CardType.Loot && card.isSingleUse)
        {
            // Suprimir visual del descarte antes de notificar, para que no aparezca hasta que llegue la animación
            SuppressDiscardVisuals(card.cardType);
            lootDiscard.Add(card);
            // Notificar descarte para actualizar UI de pilas
            OnCardDiscarded?.Invoke(player, card);
        }
        else if (card.cardType == CardType.Treasure)
        {
            (card.isPassive ? player.passiveItems : player.activeItems).Add(card);
        }

        OnCardPlayed?.Invoke(player, card);
        // Debug.Log($"[GameManager] {player.playerName} jugó {card.cardName} con objetivo {selection?.targetType}");
    }

    #endregion

    #region Validation

    /// <summary>
    /// Valida si una acción es permitida
    /// </summary>
    /// <summary>Comprar/atacar: no con algo en la cadena, una ventana de respuesta abierta, una decisión, tirada o evento pendiente.</summary>
    public bool ActionsBlockedByChain => Chain.IsRunning || Chain.IsResolving || Chain.IsWindowOpen || IsCardDecisionOpen || _rollsInFlight > 0 || _specialsInProgress > 0;

    // El temporizador llegó a 0 pero el turno aún no pudo terminar: no se permiten acciones nuevas del jugador activo
    private bool _turnTimeExpired;
    private float _expiredIdleSince = -1f;
    internal bool TurnTimeExpired => _turnTimeExpired;

    /// <summary>¿Queda algo en curso que impide cerrar un turno cuyo tiempo se agotó?</summary>
    private bool TurnBusyForExpiredEnd() =>
        isInCombat || pvpInProgress || MonsterRefillPending || RollGlobalsPending || Chain.IsRunning || IsCardDecisionOpen || IsRoomPromptOpen || CharEffectBusy || _rollsInFlight > 0
        || (_pendingDamageReplacements > 0 || _abaddonPending > 0) || awaitingDeckOverlayPlacement || awaitingLootDiscardSelection || awaitingItemDiscardSelection
        || _deckRearrange != null || _endTurnDiscardRunning || (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting);

    public bool CanPerformAction(PlayerData player, string actionType)
    {
        if (SetupIntroRunning || IsGameOver) return false; // presentación de almas globales en curso / partida terminada
        if (_turnTimeExpired && !isInCombat && actionType != "EndTurn") return false; // se acabó el tiempo: solo se termina lo que estaba en curso
        // No es el turno del jugador
        if (players[currentPlayerIndex] != player)
            return false;

        // Un jugador muerto (0 de vida hasta que se cure al final del turno) no puede jugar
        // cartas, atacar ni comprar; solo terminar el turno.
        if (player.health <= 0 && actionType != "EndTurn")
            return false;

        switch (actionType)
        {
            case "DrawCard":
                return currentPhase == GamePhase.Draw;
            
            case "PlayCard":
                // Se permite jugar cartas durante el combate (loot/activaciones), por lo que no bloqueamos por isInCombat
                return currentPhase == GamePhase.Action;
            
            case "Attack":
                // Debe estar en Acción, no estar en combate y tener ataques restantes
                return currentPhase == GamePhase.Action && !isInCombat && !pvpInProgress && GetRemainingAttacks(player) > 0 && !ActionsBlockedByChain; // no se ataca con algo en la cadena
            
            case "EndTurn":
                    return currentPhase == GamePhase.Action && !isInCombat && !pvpInProgress;
            
            case "Buy":
                    // Prohibido durante combate y mientras haya algo en la cadena (o una decisión/tirada pendiente).
                    // Regla: 1 compra por turno (tienda o mazo); There's Options da una más.
                    return currentPhase == GamePhase.Action && !isInCombat && !pvpInProgress && !ActionsBlockedByChain
                        && _purchasesThisTurn < MaxPurchasesPerTurn(player);
            
            default:
                return false;
        }
    }

    #endregion

    #region Internal Helpers

    private void ProcessStartTurnEffects()
    {
        // TODO: Activar efectos pasivos de inicio de turno
        // Debug.Log($"[GameManager] Processing start turn effects for {GetCurrentPlayer().playerName}");

        // Recargar objetos ACTIVOS del jugador actual al inicio de su turno
        var player = GetCurrentPlayer();
        _heavyHeadPending = null;
        if (player != null)
        {
            bool anyRecharged = false;
            // Heavy Is the Head: si controla más objetos, solo recarga uno (lo elige tras el looteo, ver PushHeavyHeadRecharge)
            var heavyHeld = HeavyHeadLimits(player) ? new List<CardData>() : null;
            foreach (var item in player.activeItems)
            {
                if (item == null) continue;
                // Los objetos marcados rechargeAtEndOfOwnerTurn (p.ej. Blood Lust) NO se
                // recargan acá — ya se recargaron al final del turno anterior de su dueño
                // (ver ProcessEndTurnEffects). Recargarlos también acá los dejaría listos
                // demasiado pronto (antes de tiempo, en el inicio del turno SIGUIENTE en vez
                // del final del turno propio).
                if (item.cardType == CardType.Treasure && !item.isPassive && !item.rechargeAtEndOfOwnerTurn && !item.isReady && !item.rechargeOnlyBySelf) // Spindown Dice: no se recarga al inicio del turno
                {
                    if (heavyHeld != null) { heavyHeld.Add(item); continue; }
                    item.isReady = true;
                    anyRecharged = true;
                    OnItemRecharged?.Invoke(player, item);
                }
            }
            // Ni ProcessStartTurnEffects ni ProcessEndTurnEffects disparaban ningún evento al
            // recargar — el tablero (rotación 90°/0° del ítem) solo se refrescaba si otra cosa
            // no relacionada forzaba un RefreshItems. Refrescar acá directo.
            if (anyRecharged && UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var startBoard) && startBoard != null)
            {
                startBoard.ForceRefreshItems();
            }
            if (heavyHeld != null && heavyHeld.Count == 1) RechargeItemCard(player, heavyHeld[0]); // uno solo: no hay nada que elegir
            else if (heavyHeld != null && heavyHeld.Count > 1) _heavyHeadPending = heavyHeld;
        }

        // Empujar efectos de inicio de turno de objetos pasivos a la pila (si están definidos como triggers EventTrigger con descripción 'StartOfTurn')
        if (EffectStackManagerInstance != null)
        {
            var p = GetCurrentPlayer();
            var allPassive = new List<CardData>(p.passiveItems);
            foreach (var passive in allPassive)
            {
                if (passive == null || passive.passiveModifiers == null) continue;
                foreach (var mod in passive.passiveModifiers)
                {
                    if (mod == null) continue;
                    if (mod.modifierType == PassiveModifierType.EventTrigger && mod.triggerDescription.Contains("Inicio"))
                    {
                        var list = new List<CardEffect>();
                        if (mod.triggerEffect != null) list.Add(mod.triggerEffect);
                        EffectStackManagerInstance.Push(new EffectStackManager.StackEntry(p, passive, list, null, $"Trigger inicio turno: {passive.cardName}"));
                    }
                }
            }
        }
        if (!NetworkPrototypeHelper.IsRemoteClient) StartCoroutine(StartOfTurnEffectsRoutine(GetCurrentPlayer())); // Trinkets y habitación: tras el loot de inicio de turno
    }

    private void ProcessEndTurnEffects()
    {
        EndSilencesAtEndOfTurn(); // Dead Weight: el silencio dura hasta el final del turno
        ProcessRoomEndOfTurn(); // habitación activa: Dice Room se descarta al final del turno
        PlayerData player = GetCurrentPlayer();
        // ¿Murió en este turno? (se mide ANTES de curar a todos al final del turno)
        bool ownerDiedThisTurn = player != null && player.health <= 0;

        // Límite de mano: el exceso ya se descartó en EndCurrentTurn (EndTurnDiscardRoutine) antes
        // de llegar acá. (Antes había un while sin salida que congelaba el juego.)

        // Regla oficial de Four Souls: al final de cada turno, TODOS los jugadores recuperan
        // toda su vida, y todos los monstruos que fueron dañados (pero no derrotados) también
        // vuelven a su vida completa.
        foreach (var p in players)
        {
            if (p == null || _roundOneDead.Contains(p.playerId)) continue; // los que aún no tuvieron su primer turno siguen "muertos"
            int missing = p.maxHealth - p.health;
            if (missing > 0) HealPlayer(p, missing);
        }
        if (MonsterSlotManager.Instance != null)
        {
            foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
            {
                if (slot != null && slot.HasMonster())
                {
                    // HealMonster clampea ANTES de sumar (ver ese método), así que pasar
                    // int.MaxValue es seguro y alcanza para curar completo sin tener que
                    // calcular el faltante acá.
                    MonsterSlotManager.Instance.HealMonster(slot, int.MaxValue);
                }
                if (slot != null) slot.HealCoveredMonstersToFull(); // los de debajo de una pila también se curan
            }
        }
        // HealPlayer ya dispara OnPlayerHealthChanged (mirrored normalmente). HealMonster no
        // dispara nada por su cuenta — este evento le avisa a NetworkGameBridge que hay que
        // mandar un snapshot de vida de TODOS los slots a los demás clientes, ya que el
        // polling normal (NetworkGameBridge.Update) solo vigila el slot en combate activo, y
        // acá no hay ningún combate en curso.
        OnTurnEndHealingApplied?.Invoke();

        // Revertir buffs de ataque temporales (p.ej. Blood Lust: "+1 de ataque hasta el final
        // del turno") — sin importar de quién era el turno cuando se aplicaron.
        RevertTemporaryAttackBuffs();
        RevertTempDiceBuffs();
        RevertItemCopies(); // Diplopia: deja de ser copia al final del turno
        ClearDoubleLoot(); // Two of Clubs: dura hasta el final del turno
        ClearMandatoryAttacks(); // Ambush / Conquest
        foreach (var pl in players) if (pl != null && (pl.tempRollBonus != 0 || pl.damagePrevention != 0 || pl.damageInstanceCap != 0 || pl.tempHealthBonus != 0 || pl.unlimitedLootPlays || pl.blankCardPending || pl.holyCardShield || pl.attackedMonsterDiceMod != 0 || pl.nextAttackRollMod != 0 || (pl.tempRollBuffs != null && pl.tempRollBuffs.Count > 0))) { pl.tempRollBonus = 0; pl.damagePrevention = 0; pl.damageInstanceCap = 0; pl.tempHealthBonus = 0; pl.unlimitedLootPlays = false; pl.blankCardPending = false; pl.holyCardShield = false; pl.attackedMonsterDiceMod = 0; pl.nextAttackRollMod = 0; if (pl.tempRollBuffs != null) pl.tempRollBuffs.Clear(); OnPlayerLootStateChanged?.Invoke(pl); }
        SetCreditCard(false); // Credit Card: dura hasta el final del turno
        ClearAllDamageShields();

        // Recargar acá (no en ProcessStartTurnEffects) los objetos activos del jugador que
        // terminan su turno AHORA marcados rechargeAtEndOfOwnerTurn (p.ej. Blood Lust: "al
        // final de tu turno, recarga esto").
        bool anyRechargedAtEnd = false;
        foreach (var item in player.activeItems)
        {
            if (item == null) continue;
            if (!ownerDiedThisTurn && item.cardType == CardType.Treasure && !item.isPassive && item.rechargeAtEndOfOwnerTurn && !item.isReady)
            {
                item.isReady = true;
                anyRechargedAtEnd = true;
                OnItemRecharged?.Invoke(player, item);
            }
        }
        if (!ownerDiedThisTurn && player.character == CharacterType.TheLost) RechargeCharacter(player); // The Lost: al final de tu turno, recarga tu personaje
        if (anyRechargedAtEnd && UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var endBoard) && endBoard != null)
        {
            endBoard.ForceRefreshItems();
        }

        // TODO: Otros efectos de fin de turno

        // Empujar triggers de fin de turno de pasivos a la pila
        if (EffectStackManagerInstance != null)
        {
            var p = player;
            var allPassive = new List<CardData>(p.passiveItems);
            foreach (var passive in allPassive)
            {
                if (passive == null || passive.passiveModifiers == null) continue;
                foreach (var mod in passive.passiveModifiers)
                {
                    if (mod == null) continue;
                    if (mod.modifierType == PassiveModifierType.EventTrigger && mod.triggerDescription.Contains("Fin"))
                    {
                        var list = new List<CardEffect>();
                        if (mod.triggerEffect != null) list.Add(mod.triggerEffect);
                        EffectStackManagerInstance.Push(new EffectStackManager.StackEntry(p, passive, list, null, $"Trigger fin turno: {passive.cardName}"));
                    }
                }
            }
        }
    }

    private bool ProcessCardPlay(PlayerData player, CardData card)
    {
        switch (card.cardType)
        {
            case CardType.Loot:
                // Ejecutar efectos de la carta de Loot
                // Debug.Log($"[GameManager] Ejecutando carta de Loot: {card.cardName}");
                
                if (card.sourceScriptableObject != null)
                {
                    // Ejecutar efectos desde el ScriptableObject
                    card.sourceScriptableObject.ExecuteEffects(player, this);
                }
                else
                {
                    Debug.LogWarning($"[GameManager] La carta {card.cardName} no tiene ScriptableObject asociado (carta hardcodeada)");
                }
                
                // Descartar la carta si es de un solo uso
                if (card.isSingleUse)
                {
                    // Suprimir visual del descarte antes de notificar, para que no aparezca hasta que llegue la animación
                    SuppressDiscardVisuals(card.cardType);
                    lootDiscard.Add(card);
                    // Notificar descarte para actualizar UI
                    OnCardDiscarded?.Invoke(player, card);
                }
                else
                {
                    // Si no es de un solo uso, va a objetos activos
                    GrantLootAsItem(player, card);
                }
                return true;
            
            case CardType.Treasure:
                // Los tesoros van a objetos activos/pasivos
                if (card.isPassive)
                {
                    player.passiveItems.Add(card);
                    // Debug.Log($"[GameManager] {card.cardName} agregado a objetos pasivos");
                }
                else
                {
                    player.activeItems.Add(card);
                    // Debug.Log($"[GameManager] {card.cardName} agregado a objetos activos");
                }
                return true;
            
            default:
                Debug.LogWarning($"[GameManager] Cannot play card type: {card.cardType}");
                return false;
        }
    }

    private List<CardData> GetDeck(DeckType deckType)
    {
        return deckType switch
        {
            DeckType.Loot => lootDeck,
            DeckType.Treasure => treasureDeck,
            DeckType.Monster => monsterDeck,
            DeckType.Room => roomDeck,
            _ => lootDeck
        };
    }

    /// <summary>Pila de descarte de un OBJETO del tablero: la de su tipo (los Trinkets van siempre al descarte de Loot, de la mano o del tablero).</summary>
    internal static CardType ItemDiscardType(CardData c)
    {
        return c != null ? c.cardType : CardType.Loot;
    }

    private List<CardData> GetDiscardPile(CardType cardType)
    {
        return cardType switch
        {
            CardType.Loot => lootDiscard,
            CardType.Treasure => treasureDiscard,
            CardType.Monster => monsterDiscard,
            CardType.Boss => monsterDiscard,
            CardType.Room => roomDiscard,
            _ => lootDiscard
        };
    }

    /// <summary>Cantidad de cartas en la pila de descarte indicada.</summary>
    public int GetDiscardCount(CardType cardType)
    {
        var pile = GetDiscardPile(cardType);
        return pile != null ? pile.Count : 0;
    }

    /// <summary>Copia de la pila de descarte, de la más antigua a la más reciente (la última es la de arriba).</summary>
    public List<CardData> GetDiscardCards(CardType cardType)
    {
        var pile = GetDiscardPile(cardType);
        return pile != null ? new List<CardData>(pile) : new List<CardData>();
    }

    /// <summary>Devuelve la carta superior de la pila de descarte indicada (o null si está vacía).</summary>
    public CardData GetTopDiscard(CardType cardType)
    {
        var pile = GetDiscardPile(cardType);
        if (pile == null || pile.Count == 0) return null;
        return pile[pile.Count - 1];
    }

    /// <summary>
    /// Descarta un monstruo derrotado a la pila de monstruos (si no otorgó almas). startWorldPos
    /// (world-space, normalmente slot.transform.position) es opcional: si se pasa, se anima el
    /// monstruo volando hasta la pila de descarte (antes esto nunca pasaba, ni siquiera en
    /// hotseat — el slot simplemente se vaciaba de golpe).
    /// </summary>
    public void DiscardMonster(CardData monsterCard, Vector3? startWorldPos = null)
    {
        if (monsterCard == null) return;

        // Suprimir ANTES de agregar a la pila y disparar el evento — si se suprime después
        // (como estaba antes), DiscardPileUI.HandleCardDiscarded ya alcanzó a pintar la carta
        // en el mismo frame que OnCardDiscarded se dispara, mostrándola de golpe antes de que
        // el vuelo (PlayMonsterDiscardFlight, más abajo) siquiera arranque.
        if (startWorldPos.HasValue)
        {
            SuppressDiscardVisuals(CardType.Monster);
        }

        monsterDiscard.Add(monsterCard);
        // Notificar para actualizar UI de descarte de monstruos
        OnCardDiscarded?.Invoke(null, monsterCard);
        // Debug.Log($"[GameManager] Monstruo '{monsterCard.cardName}' descartado");
        if (startWorldPos.HasValue)
        {
            PlayMonsterDiscardFlight(monsterCard, startWorldPos.Value);
            if (!NetworkPrototypeHelper.IsRemoteClient) OnMonsterDiscardFlight?.Invoke(monsterCard, startWorldPos.Value); // los clientes ven el mismo vuelo (efectos de habitación, bombas, combate)
        }
    }

    /// <summary>Servidor: un monstruo descartado vuela desde 'pos' a su pila. El bridge lo replica a los clientes.</summary>
    public event Action<CardData, Vector3> OnMonsterDiscardFlight;

    /// <summary>
    /// Reproduce el vuelo visual de un monstruo hacia su pila de descarte, sin tocar la lista
    /// interna (esa parte ya la maneja DiscardMonster en el servidor, o Network_MirrorCardDiscarded
    /// en el cliente). Separado de DiscardMonster para que NetworkGameBridge pueda dispararlo en
    /// los clientes remotos usando solo el cardId + slotIndex que ya viajan por red.
    /// </summary>
    public void PlayMonsterDiscardFlight(CardData monsterCard, Vector3 startWorldPos)
    {
        AudioManager.PlayAny(GameAudioHooks.IsBoss(monsterCard) ? GameAudioHooks.DeathLargeSfx : GameAudioHooks.DeathSmallSfx, 1f, 0.03f, 0.1f);
        // OJO: NO suprimir acá — DiscardMonster ya suprime antes de agregar a la pila y
        // disparar OnCardDiscarded (para que la pila no se pinte antes de que el vuelo llegue),
        // y este método siempre corre después de eso en el mismo flujo (local en el servidor, o
        // vía NetworkGameBridge.MonsterDiscardedFlightClientRpc en un cliente remoto). Suprimir
        // OTRA VEZ acá dejaría el contador en 2 mientras AnimateMonsterToDiscardRoutine solo
        // lo baja una vez al terminar, trabando la pila de descarte de Monstruos para siempre.
        if (monsterCard == null) return;
        StartCoroutine(AnimateMonsterToDiscardRoutine(monsterCard, startWorldPos));
    }

    private IEnumerator AnimateMonsterToDiscardRoutine(CardData monsterCard, Vector3 startPos)
    {
        GameObject temp = new GameObject("MonsterDiscardAnim");
        SpriteRenderer sr = temp.AddComponent<SpriteRenderer>();
        Sprite cardSprite = monsterCard.frontSprite;
        if (cardSprite == null && !string.IsNullOrEmpty(monsterCard.frontSpritePath))
        {
            cardSprite = Resources.Load<Sprite>(monsterCard.frontSpritePath);
        }
        sr.sprite = cardSprite;
        sr.sortingLayerName = "Default";
        sr.sortingOrder = 1000;
        temp.transform.position = startPos;
        temp.transform.localScale = Vector3.one * 0.4f;

        Vector3 targetWorldPos = startPos;
        if (Camera.main != null)
        {
            var targetScreen = TryGetDiscardPileScreenCenter(CardType.Monster);
            if (targetScreen.HasValue)
            {
                targetWorldPos = Camera.main.ScreenToWorldPoint(new Vector3(targetScreen.Value.x, targetScreen.Value.y, 10f));
                targetWorldPos.z = 0f;
            }
        }

        // Muerte: la carta tiembla y se tiñe de rojo oscuro un momento en su sitio, y recién entonces vuela al descarte.
        // Eventos y maldiciones no "mueren": van directo al descarte
        bool dies = monsterCard.monsterKind != MonsterKind.Event && monsterCard.monsterKind != MonsterKind.Curse;
        if (dies)
        {
            const float dieTime = 0.5f;
            temp.transform.DOShakePosition(dieTime, new Vector3(0.12f, 0.08f, 0f), 30, 90f, false, true).SetLink(temp);
            temp.transform.DOShakeRotation(dieTime, new Vector3(0f, 0f, 6f), 20, 90f, true).SetLink(temp);
            sr.DOColor(new Color(0.45f, 0.04f, 0.04f, 1f), dieTime * 0.6f).SetLink(temp);
            yield return new WaitForSeconds(dieTime);
        }
        if (temp == null) { ResumeDiscardVisuals(CardType.Monster, refreshNow: true); yield break; }
        temp.transform.DOKill();
        temp.transform.position = startPos;
        temp.transform.rotation = Quaternion.identity;
        sr.DOColor(Color.white, slideDuration * 0.8f).SetLink(temp); // recupera su color mientras vuela

        Vector3 midPoint = (startPos + targetWorldPos) * 0.5f;
        midPoint.y += 2f;
        Vector3[] path = new Vector3[] { startPos, midPoint, targetWorldPos };

        yield return temp.transform.DOPath(path, slideDuration, PathType.CatmullRom, PathMode.Full3D)
            .SetEase(slideEase)
            .WaitForCompletion();

        Destroy(temp);
        ResumeDiscardVisuals(CardType.Monster, refreshNow: true);
    }

    #endregion

    #region Networking Helpers (prototipo de red local)
    // Ayudas usadas exclusivamente por NetworkGameBridge. No se usan en el modo
    // local/hotseat (sin NetworkManager en escena), donde el juego se comporta
    // exactamente igual que antes de agregar estos métodos.

    /// <summary>
    /// Construye un diccionario cardId -> CardDataSO a partir de las configuraciones
    /// de mazo asignadas, para que un cliente pueda reconstruir CardData recibiendo
    /// solo IDs por red (nunca se transmiten CardData completas).
    /// </summary>
    internal Dictionary<int, CardDataSO> BuildCardRegistry()
    {
        var registry = new Dictionary<int, CardDataSO>();
        void AddConfig(DeckConfiguration config)
        {
            if (config == null || config.cards == null) return;
            foreach (var entry in config.cards)
            {
                if (entry != null && entry.card != null && !registry.ContainsKey(entry.card.cardId))
                {
                    registry[entry.card.cardId] = entry.card;
                }
            }
        }
        AddConfig(lootDeckConfig);
        AddConfig(treasureDeckConfig);
        AddConfig(monsterDeckConfig);
        AddConfig(GetRoomDeckConfig());
        AddBonusSoulsToRegistry(registry); // almas globales (no están en ningún mazo)

        // Objetos ETERNOS de los personajes: no están en ningún mazo, así que sin esto
        // ResolveCard(cardId) devolvía null para ellos en los clientes remotos (no se podía
        // elegir objetivo de Blood Lust, ni se mostraba el aviso de "carta usada" de un eterno).
        foreach (var ch in Resources.FindObjectsOfTypeAll<CharacterDataSO>())
        {
            if (ch == null || ch.eternalItems == null) continue;
            foreach (var eso in ch.eternalItems)
            {
                if (eso != null && !registry.ContainsKey(eso.cardId)) registry[eso.cardId] = eso;
                if (eso != null && eso.flipSideMonster != null && !registry.ContainsKey(eso.flipSideMonster.cardId)) registry[eso.flipSideMonster.cardId] = eso.flipSideMonster; // The Revenant
            }
        }
        return registry;
    }

    /// <summary>
    /// Devuelve el orden actual (post-mezcla) de los 3 mazos como listas de cardId.
    /// Se llama en el servidor justo después de CreateTestCards() para enviarlo a los clientes.
    /// </summary>
    internal void GetShuffledDeckIds(out List<int> lootIds, out List<int> treasureIds, out List<int> monsterIds, out List<int> roomIds)
    {
        lootIds = lootDeck.ConvertAll(c => c.cardId);
        treasureIds = treasureDeck.ConvertAll(c => c.cardId);
        monsterIds = monsterDeck.ConvertAll(c => c.cardId);
        roomIds = roomDeck.ConvertAll(c => c.cardId);
    }

    /// <summary>
    /// Aplica en el cliente el mismo orden de mazos que ya se mezcló en el servidor,
    /// reconstruyendo CardData desde el registro local (mismos ScriptableObjects,
    /// ya que ambos procesos cargan los mismos assets). Evita que cada instancia
    /// mezcle de forma independiente (lo cual las desincronizaría).
    /// </summary>
    internal void ApplySyncedDecks(List<int> lootIds, List<int> treasureIds, List<int> monsterIds, List<int> roomIds, Dictionary<int, CardDataSO> registry)
    {
        List<CardData> Rebuild(List<int> ids)
        {
            var list = new List<CardData>();
            if (ids == null) return list;
            foreach (var id in ids)
            {
                if (registry.TryGetValue(id, out var so) && so != null)
                {
                    list.Add(so.ToCardData());
                }
            }
            return list;
        }

        lootDeck = Rebuild(lootIds);
        treasureDeck = Rebuild(treasureIds);
        monsterDeck = Rebuild(monsterIds);
        roomDeck = Rebuild(roomIds);
        networkDecksApplied = true;
    }

    /// <summary>
    /// Recorta la lista de jugadores a los primeros 'count' (mínimo 1), para pruebas de
    /// red más rápidas con menos de los 4 jugadores configurados en la escena. Debe
    /// llamarse en el servidor antes de InitializeGame()/asignar índices de jugador.
    /// </summary>
    internal void TrimPlayersTo(int count)
    {
        EnsurePlayersInitialized();
        int target = Mathf.Clamp(count, 1, players.Count);
        if (players.Count > target)
        {
            players.RemoveRange(target, players.Count - target);
        }
    }

    /// <summary>
    /// Aplica en el cliente los mismos personajes que cada jugador eligió desde su
    /// propia pantalla (ver NetworkGameBridge.ServerCharacterSelectionFlow).
    /// </summary>
    internal void ApplyNetworkedCharacterSelections(List<CharacterType> characters)
    {
        EnsurePlayersInitialized();
        if (characters == null) return;
        // El pool de CharacterDataSO cargados en memoria — usado para resolver vida/monedas/
        // ataque iniciales de CADA jugador, no solo el propio. La selección local de cada
        // cliente (CharacterSelectionUI.ApplyCharacterSelections) solo aplicaba estos stats a
        // SU PROPIO jugador (su singlePlayerList de 1); para el resto, este era el único punto
        // que corría en TODOS los procesos con la lista completa — y hasta ahora solo tocaba
        // "character", nunca vida/monedas/ataque. Hoy no se nota (los 7 personajes cargados
        // comparten 2 vida / 1 ataque / 3 monedas), pero cualquier personaje con stats distintos
        // se vería mal en la pantalla de cualquiera que no sea su propio dueño.
        var allCharSO = Resources.FindObjectsOfTypeAll<CharacterDataSO>();
        for (int i = 0; i < players.Count && i < characters.Count; i++)
        {
            if (players[i] == null) continue;
            players[i].character = characters[i];
            players[i].hasChosenCharacter = true;

            CharacterDataSO so = null;
            foreach (var candidate in allCharSO)
            {
                if (candidate != null && candidate.characterType == characters[i]) { so = candidate; break; }
            }
            if (so != null)
            {
                players[i].health = so.startingHealth;
                players[i].maxHealth = so.startingHealth;
                if (so.startingSouls > 0) players[i].souls = Mathf.Max(players[i].souls, so.startingSouls); // The Lost
                players[i].maxHealthBonusApplied = 0; // ReconcilePassiveMaxHealth vuelve a sumar los +N♥ (objetos, Maggy's Blessing)
                // +N de los objetos que ya tenga (Eden con Ipecac...): si no, el cliente lo pisaba y mostraba solo el ataque base
                int itemBonus = PassiveAttackBonusOf(players[i]);
                players[i].attackDamage = so.startingAttack + itemBonus;
                if (!NetworkPrototypeHelper.IsRemoteClient) players[i].attackBonusApplied = itemBonus;
            }
        }
        // Orden de turno: los asientos se reordenan DESPUÉS de elegir personaje. Si los eternos ya se habían repartido con
        // la numeración vieja, cada jugador se quedaba con el eterno del otro además del suyo (Ceremonial Blade en The Capricious).
        bool granted = false;
        foreach (var p in players) if (p != null && (p.activeItems.Exists(c => c != null && c.isEternal) || p.passiveItems.Exists(c => c != null && c.isEternal))) { granted = true; break; }
        if (granted) GrantCharacterEternals();
    }

    /// <summary>Quita a cada jugador los eternos de personaje que no son de su personaje actual (y el objeto de Eden si ya no es Eden).</summary>
    private void StripForeignEternals()
    {
        if (players == null) return;
        var characterEternalIds = new HashSet<int>();
        foreach (CharacterType t in Enum.GetValues(typeof(CharacterType)))
        {
            var cso = FindCharacterSO(t);
            if (cso != null && cso.eternalItems != null) foreach (var e in cso.eternalItems) if (e != null) characterEternalIds.Add(e.cardId);
        }
        foreach (var p in players)
        {
            if (p == null) continue;
            var own = new HashSet<int>();
            var so = FindCharacterSO(p.character);
            if (so != null && so.eternalItems != null) foreach (var e in so.eternalItems) if (e != null) own.Add(e.cardId);
            System.Predicate<CardData> foreign = c => c != null && c.isEternal
                && ((characterEternalIds.Contains(c.cardId) && !own.Contains(c.cardId)) || (c == _edenItem && p.character != CharacterType.Eden));
            int removed = p.activeItems.RemoveAll(foreign) + p.passiveItems.RemoveAll(foreign);
            if (removed > 0)
            {
                Debug.LogWarning($"[GameManager][DIAG] StripForeignEternals: {p.playerName} tenía {removed} eterno(s) de otro personaje; se quitan.");
                RefreshBoardItems(p);
                OnItemsChanged?.Invoke(p);
            }
        }
    }

    // --- Reenvío de eventos para el cliente (mirror puro, sin re-simular) ---
    // Estos métodos permiten a NetworkGameBridge disparar en el cliente los mismos
    // eventos públicos que ya dispara el servidor, para que TODA la UI existente
    // (que ya escucha estos eventos) reaccione sin cambios. El cliente NUNCA vuelve
    // a ejecutar la lógica real (p.ej. no llama TryBuyFromShopSlot); solo refleja
    // el resultado que el servidor ya calculó.
    internal void Network_MirrorPhase(GamePhase phase) { currentPhase = phase; OnPhaseChanged?.Invoke(phase); }
    internal void Network_MirrorTurn(int playerIndex) { currentPlayerIndex = playerIndex; _turnSerial++; /* Shadow of Famine: los contadores del turno se reinician */ _purchasesThisTurn = 0; _pityUsed = false; OnPlayerTurnChanged?.Invoke(playerIndex); }
    internal void Network_MirrorCardDrawn(PlayerData p, CardData c)
    {
        if (p != null && c != null)
        {
            // La copia local del mazo de Loot sigue al servidor: si la carta robada está en la cima, sale de ahí
            if (lootDeck.Count > 0 && lootDeck[0] != null && lootDeck[0].cardId == c.cardId) lootDeck.RemoveAt(0);
            p.hand.Add(c);
        }
        OnCardDrawn?.Invoke(p, c);
    }
    internal void Network_MirrorHandCountChanged(int playerIndex, int newCount)
    {
        // Usado cuando NO se nos permite ver el contenido (mano de otro jugador):
        // solo ajustamos el tamaño de la lista con cartas "placeholder" ocultas.
        var p = GetPlayer(playerIndex);
        if (p == null) return;
        while (p.hand.Count < newCount) p.hand.Add(new CardData(-1, "(oculta)", CardType.Loot, null) { isFaceUp = false });
        while (p.hand.Count > newCount) p.hand.RemoveAt(p.hand.Count - 1);
        OnHandCountChanged?.Invoke(p);
    }
    internal void Network_MirrorCardPlayed(PlayerData p, CardData c) { OnCardPlayed?.Invoke(p, c); }
    internal void Network_MirrorCardDiscarded(PlayerData p, CardData c)
    {
        if (c == null) return;
        // El evento por sí solo alcanza para que DiscardPileUI pinte la carta recién llegada,
        // pero si NO se agrega también a la lista real (lootDiscard/treasureDiscard/monsterDiscard),
        // cualquier RefreshTop() posterior en este cliente (p.ej. tras limpiar la supresión de
        // visuals) vuelve a leer la pila como vacía, porque esa lista nunca se pobló aquí.
        CardType mirrorType = c.cardType; // los Trinkets van siempre al descarte de Loot (de la mano o del tablero)
        var discardPile = GetDiscardPile(mirrorType);
        if (!discardPile.Contains(c)) discardPile.Add(c);

        // Este mirror llega ANTES que el aviso/vuelo específico del tipo de carta (p.ej.
        // CardUsedAnnounceClientRpc para Loot, MonsterDiscardedFlightClientRpc para Monstruos —
        // ambos disparados por eventos distintos y posteriores en el servidor), así que sin
        // suprimir acá, DiscardPileUI ya pintaba la carta de golpe antes de que el vuelo
        // siquiera empezara. El vuelo correspondiente ya llama ResumeDiscardVisuals al llegar
        // (balanceando este suppress); si por algún motivo esta carta no tiene ningún vuelo
        // asociado en este cliente, el watchdog en Update() la libera solo de todas formas.
        if (c.cardType != CardType.Room) SuppressDiscardVisuals(mirrorType); // las habitaciones no tienen vuelo que libere la supresión

        DiscardingFromHand = true; // el dueño ve volar la carta desde su mano aunque sea un Trinket
        try { OnCardDiscarded?.Invoke(p, c); } finally { DiscardingFromHand = false; }
    }

    /// <summary>
    /// Vuelo de una carta de Loot descartada por penalización de muerte, para los OBSERVADORES
    /// (clientes que no son el dueño). El servidor ya anima esto localmente cuando el dueño no es
    /// su jugador local, pero nadie lo reproducía en los demás clientes — veían la carta aparecer
    /// en el descarte de golpe, recién cuando el watchdog liberaba la supresión de visuals.
    /// Reanuda los visuals del descarte al llegar (balancea el suppress de Network_MirrorCardDiscarded).
    /// </summary>
    internal void Network_MirrorLootPenaltyFlight(PlayerData p, CardData c)
    {
        if (p == null || c == null) return;
        var start = TryGetPlayerHandWorldPosition(p);
        if (start.HasValue) AnimateItemToDiscard(c, p, start.Value, 0.2f);
        else ResumeDiscardVisuals(c.cardType, refreshNow: true);
    }

    /// <summary>
    /// Saca un objeto (activo o pasivo) de la lista real de un jugador en ESTE proceso.
    /// Network_MirrorCardDiscarded (arriba) solo agrega la carta a la pila de descarte visual,
    /// nunca toca activeItems/passiveItems — sin esto, ni los observadores ni el propio jugador
    /// remoto (viendo su propio tablero) veían desaparecer un objeto destruido por la
    /// penalización de muerte, porque cada proceso tiene su propia instancia de PlayerData.
    /// </summary>
    internal void Network_MirrorItemDestroyed(PlayerData p, CardData c, Vector3 startWorldPos)
    {
        if (p == null || c == null) return;
        // La posición que manda el servidor es de SU disposición de tableros (cada pantalla pone al jugador local abajo):
        // en un cliente, un objeto propio salía volando desde el tablero del rival. Se recalcula con el tablero local.
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var localBoard) && localBoard != null)
        {
            var owned = p.activeItems.Find(x => x != null && x.cardId == c.cardId) ?? p.passiveItems.Find(x => x != null && x.cardId == c.cardId);
            var localPos = GetItemWorldPositionBeforeRemoval(localBoard, owned ?? c); // la instancia del tablero (una copia de Modeling Clay se ve con otro sprite)
            if (localPos != Vector3.zero) startWorldPos = localPos;
        }
        // cardId identifica el DISEÑO de la carta, no una copia física única (ResolveCard(id)
        // siempre reconstruye una instancia nueva) — con dos objetos iguales (p.ej. dos
        // Boomerang) en la lista, un RemoveAll por cardId borraba las DOS al destruir solo una.
        // Solo hace falta sacar UNA coincidencia, sea cual sea.
        if (!RemoveFirstByCardId(p.activeItems, c.cardId))
        {
            RemoveFirstByCardId(p.passiveItems, c.cardId);
        }
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var board) && board != null)
        {
            board.ForceRefreshItems();
        }
        // La supresión de visuals del descarte ya la hizo Network_MirrorCardDiscarded (el
        // evento genérico OnCardDiscarded llega antes que este) — acá solo faltaba el vuelo que
        // la reanuda al llegar. Sin esto, cada observador (y el propio dueño remoto) dependía
        // pura y exclusivamente del watchdog de 2.5s para ver el objeto en el descarte, sin
        // ninguna animación real.
        AnimateItemToDiscard(c, p, startWorldPos);
    }

    /// <summary>
    /// Marca un objeto activo como agotado (isReady=false) en la copia de ESTE proceso, y
    /// vuelve a disparar OnCardPlayed para reutilizar el mismo refresh de tablero
    /// (PlayerBoardDisplay.HandleCardPlayed) que ya usa cualquier otra jugada — sin esto, un
    /// observador nunca veía la carta volteada 90° cuando otro jugador usaba su objeto activo.
    /// </summary>
    internal void Network_MirrorItemActivated(PlayerData p, CardData item, int newCounters, bool newIsReady, bool isNowSoul)
    {
        if (item == null) return;
        item.isReady = newIsReady;
        item.counters = newCounters;
        if (isNowSoul && item.cardType != CardType.Soul)
        {
            // Se convirtió en alma (The Bone, 5 contadores): replicar que perdió sus habilidades.
            item.cardType = CardType.Soul;
            item.abilities.Clear();
            item.passiveModifiers.Clear();
            item.itemActivationType = ItemActivationType.Passive;
        }
        OnCardPlayed?.Invoke(p, item);
    }

    /// <summary>Igual que Network_MirrorItemActivated pero para el sentido contrario: recarga (isReady=true).</summary>
    internal void Network_MirrorItemRecharged(PlayerData p, CardData item)
    {
        if (item == null) return;
        item.isReady = true;
        OnCardPlayed?.Invoke(p, item);
    }

    /// <summary>Saca la PRIMERA carta de la lista cuyo cardId coincida (nunca todas). Devuelve true si sacó algo.</summary>
    private static bool RemoveFirstByCardId(List<CardData> list, int cardId)
    {
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] != null && list[i].cardId == cardId)
            {
                list.RemoveAt(i);
                return true;
            }
        }
        return false;
    }
    internal void Network_MirrorHealthChanged(PlayerData p, int newHealth)
    {
        Debug.Log($"[GameManager][DIAG] Network_MirrorHealthChanged: jugador={(p == null ? "NULL" : p.playerName + "#" + p.playerId)}, newHealth={newHealth}");
        if (p != null) p.health = newHealth;
        OnPlayerHealthChanged?.Invoke(p, newHealth);
    }
    internal void Network_MirrorCoinsChanged(PlayerData p, int newCoins)
    {
        if (p == null) return;
        int delta = newCoins - p.coins;
        p.coins = newCoins;
        OnPlayerCoinsChanged?.Invoke(p, newCoins);
        // ChangePlayerCoins (que solo corre en el servidor) dispara la animación de monedas
        // directamente; acá se reproduce una versión simple (sin el posicionamiento/demora
        // especial que usa el servidor) para que el cliente también la vea.
        Debug.Log($"[GameManager][DIAG] Network_MirrorCoinsChanged: {p.playerName} delta={delta}, CoinGainAnimator.Instance={(CoinGainAnimator.Instance == null ? "NULL" : "ok")}, UIRegistry={(UIRegistry.Instance == null ? "NULL" : "ok")}");
        if (delta > 0 && CoinGainAnimator.Instance != null)
        {
            // Robo (Jawbone...): las monedas salen del contador de la víctima
            Vector2? from = null;
            if (_coinGainFrom.TryGetValue(p.playerId, out var fromIdx)) { _coinGainFrom.Remove(p.playerId); from = PlayerCoinsScreenPos(GetPlayer(fromIdx)); }
            if (from.HasValue) CoinGainAnimator.Instance.PlayCoinGain(p, delta, from.Value);
            else CoinGainAnimator.Instance.PlayCoinGain(p, delta);
        }
    }
    internal void Network_MirrorPlayerAttackChanged(PlayerData p, int newAttack)
    {
        if (p == null) return;
        p.attackDamage = newAttack;
        OnPlayerAttackChanged?.Invoke(p, newAttack);
    }
    internal void Network_MirrorMonsterAttackChanged(CardData monsterCard, int newAttack)
    {
        if (monsterCard == null) return;
        monsterCard.attackDamage = newAttack;
        OnMonsterAttackChanged?.Invoke(monsterCard);
        if (MonsterSlotManager.Instance != null) MonsterSlotManager.Instance.RefreshAttackDisplay(monsterCard);
    }
    internal void Network_MirrorSoulCollected(PlayerData p, CardData c)
    {
        // Igual que Network_MirrorCardDiscarded: el evento solo no alcanza, hay que mutar el
        // dato real. AddSouls (que solo corre en el servidor) incrementa p.souls antes de
        // disparar este mismo evento una vez por alma; sin esto, la UI de almas (que lee
        // PlayerData.souls directamente) nunca se entera del cambio en ningún cliente remoto.
        if (p == null) return;
        p.souls++;
        if (HasSoulCard(p, c)) AddExtraSouls(p, c.cardId, 1); // la misma carta da otra alma (Mom!: +2)
        AddSoulCardIfNew(p, c);
        MirrorItemBecameSoul(p, c);
        OnSoulCollected?.Invoke(p, c);
    }
    internal void Network_MirrorPlayerDamaged(PlayerData p) { OnPlayerDamaged?.Invoke(p); }
    internal void Network_MirrorPlayerDied(PlayerData p) { OnPlayerDied?.Invoke(p); }
    internal void Network_MirrorPlayerWon(PlayerData p) { OnPlayerWon?.Invoke(p); }
    /// <summary>
    /// isInCombat/combatSlot/combatPlayer son los campos REALES que usa IsInCombatSlot() —
    /// consultado por OnAttackClicked y el doble-click en WorldTargetable para decidir si el
    /// próximo click debe iniciar un combate nuevo (RequestAttackServerRpc) o continuar el
    /// actual (RequestCombatRollServerRpc). Antes este mirror solo disparaba el evento
    /// (para el highlight visual) pero NUNCA tocaba estos campos — en cualquier cliente
    /// remoto, IsInCombatSlot() devolvía false SIEMPRE, sin importar lo que hiciera el
    /// servidor. Con un monstruo de más de 1 golpe, esto se notaba en cuanto el atacante
    /// remoto intentaba la segunda tirada: el juego trataba de iniciar un combate nuevo
    /// mientras el servidor todavía tenía uno en curso, y lo rechazaba.
    /// </summary>
    internal void Network_MirrorCombatStarted(PlayerData p, MonsterSlot s)
    {
        isInCombat = true;
        combatPlayer = p;
        combatSlot = s;
        combatAwaitingRoll = true;
        combatIsRolling = false;
        combatRollRequested = false;
        OnCombatStarted?.Invoke(p, s);
    }
    internal void Network_MirrorCombatEnded(PlayerData p, MonsterSlot s)
    {
        isInCombat = false;
        combatPlayer = null;
        combatSlot = null;
        combatAwaitingRoll = false;
        combatIsRolling = false;
        combatRollRequested = false;
        OnCombatEnded?.Invoke(p, s);
        ClearAllCombatHighlights();
    }
    internal void Network_MirrorShopUpdated(List<CardData> shop) { _shopFromServer = true; shopRevealed = new List<CardData>(shop); OnShopUpdated?.Invoke(new List<CardData>(shopRevealed)); }
    /// <summary>Cliente: ya recibió la tienda real del servidor (su propio armado inicial no la pisa: p. ej. una maldición que ya rebotó).</summary>
    private bool _shopFromServer;
    internal void Network_MirrorTreasurePurchased(PlayerData p, CardData c, int slot)
    {
        if (p == null || c == null) return;

        // Suprimir el refresh de items ANTES de mutar activeItems/passiveItems y disparar el
        // evento: sin esto, PlayerBoardDisplay.RefreshItems() (suscrita a OnCardPlayed más
        // abajo) pinta el tesoro en el tablero de inmediato, antes de que el vuelo
        // (AnimateTreasurePurchaseObserved, disparado después por NetworkGameBridge) siquiera
        // arranque — la animación termina siendo un adorno de más sobre un ítem que ya estaba
        // ahí. AnimateTreasurePurchaseObservedRoutine es quien reanuda el refresh al terminar.
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var boardToSuppress) && boardToSuppress != null)
        {
            boardToSuppress.SuppressItemRefresh(true);
        }

        // TryBuyFromShopSlot/TryBuyFromTreasureDeck (que solo corren en el servidor) agregan
        // la carta a activeItems/passiveItems ahí mismo; acá se replica esa misma mutación
        // de datos en el cliente, que de otro modo nunca se enteraría de que el jugador
        // ahora controla ese ítem (el tablero se quedaba sin mostrarlo).
        (c.isPassive ? p.passiveItems : p.activeItems).Add(c);
        OnTreasurePurchased?.Invoke(p, c, slot);
        // TryBuyFromShopSlot/TryBuyFromTreasureDeck también disparan OnCardPlayed en el
        // servidor (lo que hace que PlayerBoardDisplay.RefreshItems() se actualice); se
        // reproduce acá porque no reflejamos OnCardPlayed de forma genérica (por la
        // privacidad de la mano en el caso de cartas de Loot jugadas).
        OnCardPlayed?.Invoke(p, c);
    }
    internal void Network_MirrorDiceRolled(int value)
    {
        // RollDice() anima diceRollerUI de forma imperativa y solo corre en el servidor;
        // acá se reproduce la MISMA animación (agitado de dado) en el cliente, pero forzada
        // a terminar en el valor que el servidor ya calculó de verdad.
        if (diceRollerUI != null)
        {
            diceRollerUI.RollDice(6, (_) => OnDiceRolled?.Invoke(value), value);
        }
        else
        {
            OnDiceRolled?.Invoke(value);
        }
    }
    internal void Network_MirrorTimerUpdated(float remaining, float total)
    {
        // Además de disparar el evento, actualizar los campos por si algo los lee
        // directamente en vez de suscribirse a OnTurnTimerUpdated (p.ej. si el timer se ve
        // "congelado" en el cliente porque nunca corre su propio Update() autoritativo).
        turnTimeRemaining = remaining;
        turnDurationSeconds = total;
        turnTimerActive = true;
        OnTurnTimerUpdated?.Invoke(remaining, total);
    }
    /// <summary>Duración de cada turno (la elige el host en el menú: 1 a 10 minutos).</summary>
    public void SetTurnDuration(float seconds)
    {
        turnDurationSeconds = Mathf.Clamp(seconds, 60f, 600f);
        turnMinutes = Mathf.FloorToInt(turnDurationSeconds / 60f);
        turnSeconds = Mathf.RoundToInt(turnDurationSeconds - turnMinutes * 60f);
    }

    internal void Network_MirrorTimerExpired() { turnTimerActive = false; OnTurnTimerExpired?.Invoke(); }

    #endregion

    #region Public Accessors

    public PlayerData GetCurrentPlayer()
    {
        if (players == null || players.Count == 0)
            return null;
        if (currentPlayerIndex < 0 || currentPlayerIndex >= players.Count)
            return null;
        return players[currentPlayerIndex];
    }

    public PlayerData GetPlayer(int index)
    {
        return index >= 0 && index < players.Count ? players[index] : null;
    }

    public GamePhase GetCurrentPhase()
    {
        return currentPhase;
    }

    public List<PlayerData> GetAllPlayers()
    {
        return new List<PlayerData>(players);
    }

    #endregion

    #region Active Item Usage

    /// <summary>
    /// Verifica si un objeto activo puede activarse en este momento.
    /// Regla: Los objetos ACTIVOS pueden usarse en turnos de cualquier jugador, siempre que estén listos (isReady).
    /// </summary>
    public bool CanActivateItem(PlayerData owner, CardData item)
    {
        if (owner == null || item == null) return false;
        if (item.silenced || item.flipped) return false; // Dead Weight (silenciado) / Anima Sola dada vuelta
        if (TrinityShieldBlocks(owner)) return false; // Trinity Shield
        if (FamineBlocksAbility(owner)) return false; // Shadow of Famine
        if (ChainBlocksPlays) return false;
        // Debe ser un tesoro activo del propietario
        bool owned = owner.activeItems.Contains(item);
        if (!owned) return false;
        if (item.cardType != CardType.Treasure || item.isPassive) return false;

        // Debe estar cargado/listo
        if (!item.isReady) return false;

        // Un objeto ACTIVO (que se tapea) solo se activa en el turno de su dueño, en su fase de
        // acción — no durante el robo/inicio/fin de turno ni en el turno de otro jugador.
        if (!IsOwnersActionPhase(owner)) return false;
        return true;
    }

    /// <summary>¿Es el turno de 'owner' y está en su fase de acción? (requisito para activar un objeto Activo)</summary>
    public bool IsOwnersActionPhase(PlayerData owner)
    {
        var current = GetCurrentPlayer();
        return owner != null && owner.health > 0 && current != null && current.playerId == owner.playerId && currentPhase == GamePhase.Action;
    }

    /// <summary>
    /// Intenta activar un objeto activo inmediatamente (solo efectos sin objetivo).
    /// Marca el objeto como agotado (isReady=false) si se ejecuta con éxito.
    /// </summary>
    public bool UseActiveItem(PlayerData owner, CardData item)
    {
        if (!CanActivateItem(owner, item))
        {
            Debug.LogWarning("[Items] No se puede activar el objeto ahora (no es del jugador, no es activo o no está listo)");
            return false;
        }

        DeclareActiveItem(owner, item, null);
        // Debug.Log($"[Items] {owner.playerName} activó: {item.cardName}");
        return true;
    }

    /// <summary>
    /// Variante que soporta objetivos: inicia selección si algún efecto lo requiere, y al confirmar ejecuta y agota el objeto.
    /// </summary>
    public void RequestUseActiveItem(PlayerData owner, CardData item)
    {
        if (!CanActivateItem(owner, item))
        {
            Debug.LogWarning("[Items] No se puede activar este objeto en este momento");
            return;
        }

        if (!DoesItemRequireTarget(item, out var allowed))
        {
            UseActiveItem(owner, item);
            return;
        }

        if (TargetingManager.Instance == null)
        {
            Debug.LogError("[Items] No TargetingManager available to select a target for item activation");
            return;
        }

        OnTargetingStarted?.Invoke(owner, item);
        SetLinkSelectionSource(item);
        BeginTargetSelection(allowed, (selection) =>
        {
            ResolveActiveItemWithTarget(owner, item, selection);
        });
    }

    /// <summary>
    /// ¿Alguno de los efectos de este objeto requiere que el jugador elija un objetivo? Usado
    /// tanto acá (host local) como por NetworkGameBridge (para saber si tiene que abrirle el
    /// targeting al cliente remoto dueño del objeto, en vez de resolverlo directo).
    /// </summary>
    public bool DoesItemRequireTarget(CardData item, out System.Collections.Generic.HashSet<TargetType> allowedTargets)
    {
        allowedTargets = new System.Collections.Generic.HashSet<TargetType>();
        bool requiresTarget = false;
        var so = item?.sourceScriptableObject;
        if (so != null && so.effects != null)
        {
            foreach (var e in so.effects)
            {
                if (e == null) continue;
                if (e.RequiresTarget)
                {
                    requiresTarget = true;
                    foreach (var t in e.AllowedTargets) allowedTargets.Add(t);
                }
            }
        }
        return requiresTarget;
    }

    /// <summary>
    /// Ejecuta un objeto activo CON un objetivo ya elegido (targeting local del host, o
    /// selección remota resuelta por NetworkGameBridge.SubmitItemTargetSelectionServerRpc) y lo
    /// agota. Revalida el estado por si cambió mientras se elegía el objetivo.
    /// </summary>
    public void ResolveActiveItemWithTarget(PlayerData owner, CardData item, TargetSelection selection)
    {
        if (!CanActivateItem(owner, item)) return; // revalidar estado
        DeclareActiveItem(owner, item, selection);
    }

    /// <summary>Declara la activación de un objeto de una sola habilidad: tapea ahora, efectos al resolver la cadena.</summary>
    private void DeclareActiveItem(PlayerData owner, CardData item, TargetSelection selection)
    {
        if (item.itemActivationType != ItemActivationType.PaidActive) item.isReady = false; // los objetos de paga no se tapean
        OnCardPlayed?.Invoke(owner, item);
        OnItemActivated?.Invoke(owner, item);
        FireItemActivatedTriggers(owner, item);
        OnAbilityActivatedForRooms(owner, item); // Shadow of Famine / Static Shock

        var link = new ChainLink
        {
            kind = ChainLinkKind.ItemAbility, owner = owner, card = item, abilityIndex = -1, target = selection,
            label = item.cardName
        };
        link.resolve = () =>
        {
            if (item.sourceScriptableObject != null)
            {
                item.sourceScriptableObject.ExecuteEffects(owner, this, selection);
            }
            else
            {
                Debug.LogWarning($"[Items] {item.cardName} no tiene efectos asociados (SO null)");
            }
            OnItemStateChanged?.Invoke(owner, item);
            ConsumeOneShotCopy(owner, item); // Placebo: usada la habilidad copiada, vuelve a ser Placebo
            return true;
        };
        PushChainLink(link);
    }

    #endregion

    #region Item Abilities (multi-habilidad, ej: The Bone)

    /// <summary>
    /// Suma contadores a un objeto (nunca por debajo de 0) y avisa vía OnItemCountersChanged.
    /// Usado por AddCounterEffect.
    /// </summary>
    public void AddCounters(PlayerData owner, CardData item, int amount)
    {
        if (item == null || amount == 0) return;
        item.counters = Mathf.Max(0, item.counters + amount);
        Debug.Log($"[Items][DIAG] AddCounters: '{item.cardName}' de {owner?.playerName} ahora tiene {item.counters} contadores");
        OnItemCountersChanged?.Invoke(owner, item);
    }

    /// <summary>
    /// Remueve contadores de un objeto. Devuelve false (sin mutar nada) si no alcanzan.
    /// </summary>
    public bool SpendCounters(PlayerData owner, CardData item, int amount)
    {
        if (item == null || amount <= 0) return true;
        if (item.counters < amount) return false;
        item.counters -= amount;
        OnItemCountersChanged?.Invoke(owner, item);
        return true;
    }

    /// <summary>
    /// ¿'owner' puede pagar el costo de 'ability' en este momento? No muta nada.
    /// </summary>
    private bool CanAffordAbilityCost(PlayerData owner, CardData item, ItemAbility ability)
    {
        switch (ability.costType)
        {
            case ItemActivationCostType.None:
                return true;
            case ItemActivationCostType.PayCounters:
                return item.counters >= ability.costAmount;
            case ItemActivationCostType.PayCoins:
                return owner.coins >= ability.costAmount;
            case ItemActivationCostType.PayHealth:
                return owner.health >= ability.costAmount; // pagar vida no se previene con escudos
            case ItemActivationCostType.DiscardLoot:
                int lootCount = 0;
                foreach (var c in owner.hand)
                {
                    if (c.cardType == CardType.Loot) lootCount++;
                }
                return lootCount >= ability.costAmount;
            case ItemActivationCostType.GiveItem:
                return GetDonatableItems(owner, item).Count > 0 && HasOtherLivingPlayer(owner);
            default:
                // Custom: el costo específico lo valida/paga el propio efecto.
                return true;
        }
    }

    /// <summary>
    /// Cobra el costo de 'ability' (ya validado por CanAffordAbilityCost). Para DiscardLoot,
    /// descarta las últimas N cartas de Loot encontradas en la mano (sin selección dirigida por
    /// el jugador — ninguna carta actual usa este costo en el camino multi-habilidad).
    /// </summary>
    private void PayAbilityCost(PlayerData owner, CardData item, ItemAbility ability)
    {
        switch (ability.costType)
        {
            case ItemActivationCostType.PayCounters:
                SpendCounters(owner, item, ability.costAmount);
                break;
            case ItemActivationCostType.PayCoins:
                PayCoins(owner, ability.costAmount);
                break;
            case ItemActivationCostType.PayHealth:
                PayHealthCost(owner, ability.costAmount, ability.healthCostCountsAsDamage);
                break;
            case ItemActivationCostType.DiscardLoot:
                int remaining = ability.costAmount;
                for (int i = owner.hand.Count - 1; i >= 0 && remaining > 0; i--)
                {
                    if (owner.hand[i].cardType == CardType.Loot)
                    {
                        DiscardCard(owner, owner.hand[i]);
                        remaining--;
                    }
                }
                break;
            // None, Custom: nada que pagar acá.
        }
    }

    /// <summary>Diagnóstico: por qué una habilidad de objeto puede o no activarse ahora (para logs).</summary>
    public string ExplainAbility(PlayerData owner, CardData item, int idx)
    {
        if (owner == null || item == null) return "owner/item null";
        if (item.abilities == null || idx < 0 || idx >= item.abilities.Count) return $"{item.cardName}: habilidad {idx} inexistente (abilities={(item.abilities == null ? -1 : item.abilities.Count)})";
        var a = item.abilities[idx];
        bool owned = owner.activeItems.Contains(item) || owner.passiveItems.Contains(item);
        return $"{item.cardName}[{idx}] '{a.label}': propio={owned}, enRespuesta={a.usableInResponse}, tipo={a.activationType}, listo={item.isReady}, " +
               $"contadores={item.counters}, costo={a.costType}x{a.costAmount}, ventanaAbierta={Chain.IsWindowOpen}, vida={owner.health}, " +
               $"esDelTurno={(GetCurrentPlayer() == owner)}, fase={currentPhase}, CanActivateAbility={CanActivateAbility(owner, item, idx)}";
    }

    /// <summary>
    /// Verifica si la habilidad 'abilityIndex' de un objeto multi-habilidad puede activarse ahora.
    /// El chequeo de isReady solo aplica a habilidades Active (tapeo); las PaidActive solo
    /// dependen de poder pagar el costo cada vez.
    /// </summary>
    public bool CanActivateAbility(PlayerData owner, CardData item, int abilityIndex)
    {
        if (owner == null || item == null || item.abilities == null) return false;
        if (item.silenced || item.flipped) return false; // Dead Weight (silenciado) / Anima Sola dada vuelta
        if (TrinityShieldBlocks(owner)) return false; // Trinity Shield: ni objetos ni la carta de personaje (su efecto también juega Loot)
        if (ChainBlocksPlays) return false; // solo se puede activar dentro de una ventana de respuesta
        if (FamineBlocksAbility(owner)) return false; // Shadow of Famine
        if (abilityIndex < 0 || abilityIndex >= item.abilities.Count) return false;
        bool owned = owner.activeItems.Contains(item) || owner.passiveItems.Contains(item);
        if (!owned) return false;

        var ability = item.abilities[abilityIndex];

        // Habilidad que responde a una tirada (D6, The Bone +1): solo con la ventana de respuesta
        // abierta, en el turno de cualquiera (no exige "turno propio"), con el dueño vivo.
        if (ability.usableInResponse && (Chain.IsWindowOpen || !ability.usableOutsideResponse))
        {
            if (!Chain.IsWindowOpen || owner.health <= 0) return false;
            if (ability.activationType == ItemActivationType.Active && !item.isReady) return false;
            if (!CanAffordAbilityCost(owner, item, ability)) return false;
            // Cada efecto puede exigir condiciones (p.ej. un reroll solo si hay una tirada en la cadena)
            if (ability.effects != null)
            {
                foreach (var e in ability.effects)
                {
                    if (e != null && !e.CanPlayNow(this, owner)) return false;
                }
            }
            return true;
        }

        if (ability.activationType == ItemActivationType.Active && !item.isReady) return false;
        // Fuera de una ventana de respuesta, toda habilidad (también las "$:" pagadas, como Donation Machine) solo en su turno, fase de acción
        if (!IsOwnersActionPhase(owner)) return false;
        if (!CanAffordAbilityCost(owner, item, ability)) return false;
        // Cada efecto puede exigir condiciones (Incubus/Guppy's Head: otro jugador con cartas en la mano...)
        if (ability.effects != null)
            foreach (var e in ability.effects)
                if (e != null && !e.CanPlayNow(this, owner)) return false;
        return true;
    }

    /// <summary>
    /// ¿Alguno de los efectos de esta habilidad requiere que el jugador elija un objetivo?
    /// Análogo a DoesItemRequireTarget, pero leyendo de item.abilities[abilityIndex].effects
    /// en vez de sourceScriptableObject.effects.
    /// </summary>
    public bool DoesAbilityRequireTarget(CardData item, int abilityIndex, out System.Collections.Generic.HashSet<TargetType> allowedTargets)
    {
        allowedTargets = new System.Collections.Generic.HashSet<TargetType>();
        bool requiresTarget = false;
        if (item?.abilities == null || abilityIndex < 0 || abilityIndex >= item.abilities.Count) return false;

        var ability = item.abilities[abilityIndex];
        if (ability.effects != null)
        {
            foreach (var e in ability.effects)
            {
                if (e == null) continue;
                if (e.RequiresTarget)
                {
                    requiresTarget = true;
                    foreach (var t in e.AllowedTargets) allowedTargets.Add(t);
                }
            }
        }
        return requiresTarget;
    }

    /// <summary>
    /// Intenta activar una habilidad inmediatamente (solo efectos sin objetivo), o inicia
    /// selección de objetivo si algún efecto lo requiere. Análogo a RequestUseActiveItem.
    /// </summary>
    public void RequestUseAbility(PlayerData owner, CardData item, int abilityIndex)
    {
        if (!CanActivateAbility(owner, item, abilityIndex))
        {
            Debug.LogWarning("[Items] No se puede activar esta habilidad en este momento");
            return;
        }

        if (!DoesAbilityRequireTarget(item, abilityIndex, out var allowed))
        {
            UseAbility(owner, item, abilityIndex);
            return;
        }

        if (TargetingManager.Instance == null)
        {
            Debug.LogError("[Items] No TargetingManager available to select a target for ability activation");
            return;
        }

        OnTargetingStarted?.Invoke(owner, item);
        SetLinkSelectionSource(item, abilityIndex);
        BeginTargetSelection(allowed, (selection) =>
        {
            ResolveAbilityWithTarget(owner, item, abilityIndex, selection);
        });
    }

    /// <summary>
    /// Activa una habilidad sin objetivo: paga el costo, ejecuta sus efectos, y tapea el objeto
    /// solo si la habilidad es Active (las PaidActive nunca tapean).
    /// </summary>
    private bool UseAbility(PlayerData owner, CardData item, int abilityIndex)
    {
        if (!CanActivateAbility(owner, item, abilityIndex)) return false;
        DeclareAbility(owner, item, abilityIndex, null);
        return true;
    }

    /// <summary>
    /// Activa una habilidad CON un objetivo ya elegido (targeting local del host, o selección
    /// remota resuelta por NetworkGameBridge.SubmitAbilityTargetSelectionServerRpc). Revalida el
    /// estado por si cambió mientras se elegía el objetivo.
    /// </summary>
    public void ResolveAbilityWithTarget(PlayerData owner, CardData item, int abilityIndex, TargetSelection selection)
    {
        if (!CanActivateAbility(owner, item, abilityIndex)) return; // revalidar estado
        DeclareAbility(owner, item, abilityIndex, selection);
    }

    /// <summary>
    /// Declara la activación: paga el costo y tapea el objeto AHORA (se avisa a todos con
    /// OnItemActivated) y apila el eslabón; los efectos ocurren al resolver la cadena.
    /// </summary>
    private void DeclareAbility(PlayerData owner, CardData item, int abilityIndex, TargetSelection selection)
    {
        var ability = item.abilities[abilityIndex];
        // Costo que se paga eligiendo ANTES de entrar en la cadena (Contract from Below: destruir 2 objetos): si lo cancelan
        // con Butter Bean, el costo ya se pagó y el efecto no ocurre
        if (ability.effects != null && ability.effects.Exists(e => e is ContractFromBelowEffect))
        {
            BeginContractCost(owner, () =>
            {
                if (!owner.activeItems.Contains(item) && !owner.passiveItems.Contains(item)) return;
                PushAbilityLink(owner, item, abilityIndex, ability, selection);
            });
            return;
        }
        // Descartar Loot como costo (Smelter, Bag of Crafting, IBS): siempre por la rutina, que elige en el abanico si sobran cartas
        // y hace volar al descarte las que se pagan. Antes, con justo las cartas del costo (p.ej. una sola en la mano), se descartaban
        // sin avisar al cliente y la carta seguía dibujada en su mano
        if (ability.costType == ItemActivationCostType.DiscardLoot && LootInHand(owner).Count > 0)
        {
            StartCoroutine(Busy(DiscardLootCostRoutine(owner, item, abilityIndex, ability, selection)));
            return;
        }
        PayAbilityCost(owner, item, ability);
        PushAbilityLink(owner, item, abilityIndex, ability, selection);
    }

    private int _abilityCostPending; // pagando un costo de "descarta Loot": la ventana de la cadena no se cierra mientras tanto

    private System.Collections.IEnumerator DiscardLootCostRoutine(PlayerData owner, CardData item, int abilityIndex, ItemAbility ability, TargetSelection selection)
    {
        _abilityCostPending++;
        try
        {
        for (int n = 0; n < ability.costAmount; n++)
        {
            var loot = LootInHand(owner);
            if (loot.Count == 0) break;
            CardData pick = null;
            if (loot.Count <= ability.costAmount - n) pick = loot[loot.Count - 1]; // no sobra ninguna: no hay nada que elegir
            else yield return StartCoroutine(PickHandCardRoutine(owner, 2, c => pick = c));
            if (pick == null || !owner.hand.Contains(pick)) pick = loot[loot.Count - 1]; // sin respuesta: la última
            // Igual que Mom's Box: el evento de la pena de muerte saca la carta de la mano del cliente y la hace volar al descarte
            Vector3? startPos = TryGetPlayerHandWorldPosition(owner);
            int handIndex = owner.hand.IndexOf(pick);
            DiscardCard(owner, pick);
            OnDeathPenaltyLootDiscarded?.Invoke(owner, pick, handIndex);
            if (!IsLocalPlayer(owner))
            {
                if (startPos.HasValue) AnimateItemToDiscard(pick, owner, startPos.Value, 0.2f);
                else ResumeDiscardVisuals(pick.cardType, refreshNow: true);
            }
            yield return new WaitForSeconds(slideDuration + 0.3f);
        }
        if (!owner.activeItems.Contains(item) && !owner.passiveItems.Contains(item)) yield break;
        PushAbilityLink(owner, item, abilityIndex, ability, selection);
        }
        finally { _abilityCostPending = Mathf.Max(0, _abilityCostPending - 1); }
    }

    private void PushAbilityLink(PlayerData owner, CardData item, int abilityIndex, ItemAbility ability, TargetSelection selection)
    {
        if (ability.activationType == ItemActivationType.Active)
        {
            item.isReady = false;
        }
        OnCardPlayed?.Invoke(owner, item);
        OnItemActivated?.Invoke(owner, item);
        FireItemActivatedTriggers(owner, item);
        OnAbilityActivatedForRooms(owner, item); // Shadow of Famine / Static Shock

        var link = new ChainLink
        {
            kind = ChainLinkKind.ItemAbility, owner = owner, card = item, abilityIndex = abilityIndex, target = selection,
            label = string.IsNullOrEmpty(ability.label) ? item.cardName : $"{item.cardName}: {ability.label}"
        };
        link.resolve = () =>
        {
            if (ability.effects != null)
            {
                foreach (var effect in ability.effects)
                {
                    effect?.Execute(owner, item, this, selection);
                }
            }
            // Contadores/alma/tapeo pudieron cambiar al resolver: sincronizar a los demás
            OnItemStateChanged?.Invoke(owner, item);
            ConsumeOneShotCopy(owner, item); // Placebo: usada la habilidad copiada, vuelve a ser Placebo
            return true;
        };
        PushChainLink(link);
    }

    #endregion

    #region Player Stats Management

    /// <summary>
    /// Un buff de ataque temporal aplicado por un efecto (p.ej. Blood Lust: "+1 de ataque hasta
    /// el final del turno"). Se guarda para poder revertirlo exactamente en ProcessEndTurnEffects,
    /// sin importar qué otros cambios de attackDamage hayan ocurrido mientras tanto.
    /// </summary>
    private class TemporaryAttackBuff
    {
        public PlayerData targetPlayer;
        public CardData targetMonsterCard;
        public int amount;
    }
    private readonly List<TemporaryAttackBuff> _pendingTempAttackBuffs = new List<TemporaryAttackBuff>();

    // ---------------------------------------------------------------- Sleight of Hand: mirar y reordenar la cima de un mazo
    // El efecto (RearrangeDeckTopEffect) inicia una sesión en el SERVIDOR para el mazo elegido como objetivo; el dueño ve hasta 5 cartas de la
    // cima y devuelve el nuevo orden. La cadena espera (ChainManager.ResolutionHold) y el fin de turno queda bloqueado.

    private const int DeckPeekCount = 5;
    private const float DeckRearrangeTimeoutSeconds = GameClock.NoLimit;

    private class DeckRearrangeSession
    {
        public PlayerData player;
        public DeckType deck;
        public List<CardData> peeked;     // cima -> fondo (orden original)
        public float deadline;
        public bool pickOne;              // elegir 1 para la cima; el resto al fondo (El Emperador / El Ermitaño)
        public int mode;                  // 0 normal; 1 Ouija Board (evento a un espacio, resto al fondo al azar); 2 More Options (solo mirar)
    }
    private DeckRearrangeSession _deckRearrange;
    public bool DeckPickOneActive => _deckRearrange != null && _deckRearrange.pickOne;

    public bool IsDeckRearrangeActive => _deckRearrange != null;
    public PlayerData DeckRearrangePlayer => _deckRearrange != null ? _deckRearrange.player : null;

    /// <summary>Servidor: cartas de la cima (cima -> fondo) que el dueño debe ordenar.</summary>
    public event Action<PlayerData, DeckType, List<CardData>> OnDeckCardsRevealed;
    /// <summary>Servidor: aviso a los demás ("X mira el mazo de Y"); on=false lo cierra.</summary>
    public event Action<PlayerData, int, bool, int> OnDeckPeekAnnounce; // (jugador, mazo, on, cardId de la carta que lo originó o -1)

    /// <summary>Cartas de la cima de un mazo, de la cima hacia el fondo. Loot/Monstruo: índice 0 es la cima; Tesoro: el último.</summary>
    public List<CardData> PeekDeckTop(DeckType type, int n)
    {
        var deck = GetDeck(type);
        n = Mathf.Min(n, deck.Count);
        var result = new List<CardData>();
        for (int i = 0; i < n; i++) result.Add(type == DeckType.Treasure ? deck[deck.Count - 1 - i] : deck[i]);
        return result;
    }

    /// <summary>Reescribe la cima de un mazo. order[i] = índice (dentro de las cartas originales cima->fondo) de la carta que debe quedar en la posición i.</summary>
    private bool ApplyDeckTopOrder(DeckType type, List<CardData> peeked, int[] order)
    {
        if (peeked == null || order == null || order.Length != peeked.Count) return false;
        var seen = new bool[peeked.Count];
        foreach (var idx in order)
        {
            if (idx < 0 || idx >= peeked.Count || seen[idx]) return false;
            seen[idx] = true;
        }
        var deck = GetDeck(type);
        if (deck.Count < peeked.Count) return false;
        for (int i = 0; i < order.Length; i++)
        {
            var card = peeked[order[i]];
            if (type == DeckType.Treasure) deck[deck.Count - 1 - i] = card; else deck[i] = card;
        }
        return true;
    }

    /// <summary>order[0] = carta elegida (queda en la cima); el resto de las cartas mirados va al fondo del mazo en su orden.</summary>
    private void ApplyDeckPickOne(DeckType type, List<CardData> peeked, int[] order)
    {
        if (peeked == null || order == null || order.Length != peeked.Count || peeked.Count == 0) return;
        var seen = new bool[peeked.Count];
        foreach (var idx in order) { if (idx < 0 || idx >= peeked.Count || seen[idx]) return; seen[idx] = true; }
        var deck = GetDeck(type);
        if (deck.Count < peeked.Count) return;
        bool top0 = type != DeckType.Treasure; // Loot/Monstruo/Habitación: cima = índice 0; Tesoro: último
        // quitar las cartas mirados
        for (int i = 0; i < peeked.Count; i++) deck.RemoveAt(top0 ? 0 : deck.Count - 1);
        var rest = new List<CardData>();
        for (int i = 1; i < order.Length; i++) rest.Add(peeked[order[i]]);
        if (top0) { deck.AddRange(rest); deck.Insert(0, peeked[order[0]]); }          // resto al fondo (final), la elegida arriba
        else { deck.InsertRange(0, rest); deck.Add(peeked[order[0]]); }                // Tesoro: fondo = índice 0
    }

    /// <summary>Llamado por RearrangeDeckTopEffect al resolver la habilidad (solo servidor). El mazo ya fue elegido como objetivo.</summary>
    public void BeginDeckRearrange(PlayerData owner, DeckType deck, CardData source = null, bool pickOne = false, int count = 0)
    {
        if (owner == null || _deckRearrange != null) return;
        var cards = PeekDeckTop(deck, count > 0 ? count : DeckPeekCount);
        if (cards.Count == 0) { Debug.Log("[GameManager] Sleight of Hand: el mazo elegido está vacío."); return; }
        _deckRearrange = new DeckRearrangeSession { player = owner, deck = deck, peeked = cards, pickOne = pickOne, deadline = GameClock.Now + DeckRearrangeTimeoutSeconds };
        PauseTurnTimer();
        int srcId = source != null ? source.cardId : -1;
        OnDeckPeekAnnounce?.Invoke(owner, (int)deck, true, srcId);
        ShowDeckPeekMessageLocal(owner, (int)deck, true, source);
        OnDeckCardsRevealed?.Invoke(owner, deck, cards);
        if (IsLocalPlayer(owner) && DeckRearrangeUI.Instance != null) DeckRearrangeUI.Instance.ShowOrder(deck, cards, pickOne);
    }

    /// <summary>Servidor: el dueño envió el orden final (permutación de índices). Un orden inválido deja el mazo como estaba.</summary>
    public void SubmitDeckOrder(int[] order)
    {
        var s = _deckRearrange;
        if (s == null) return;
        if (s.mode == 2) { } // More Options: solo mirar, el mazo queda igual
        else if (s.mode == 1) { ApplyOuija(s, order); } // Ouija Board
        else if (s.mode == 4) { ApplyBlackCandleBottom(s, order); } // Black Candle: el resto al fondo en el orden elegido
        else if (s.pickOne) ApplyDeckPickOne(s.deck, s.peeked, order);
        else if (!ApplyDeckTopOrder(s.deck, s.peeked, order)) Debug.LogWarning("[GameManager] Orden de mazo inválido; se conserva el original.");
        EndDeckRearrange();
    }

    private void EndDeckRearrange()
    {
        var s = _deckRearrange;
        if (s == null) return;
        _deckRearrange = null;
        ResumeTurnTimer();
        OnDeckPeekAnnounce?.Invoke(s.player, -1, false, -1);
        ShowDeckPeekMessageLocal(s.player, -1, false, null);
        if (DeckRearrangeUI.Instance != null) DeckRearrangeUI.Instance.Hide();
        // El cierre para un dueño remoto lo manda NetworkGameBridge (OnDeckPeekAnnounce con on=false)
    }

    /// <summary>Acción del jugador local (UI): en el servidor se aplica directo; en un cliente remoto viaja por RPC.</summary>
    public void RequestSubmitDeckOrder(int[] order)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.SubmitDeckOrderServerRpc(order);
        else SubmitDeckOrder(order);
    }

    /// <summary>True (en cada proceso) mientras alguien está ordenando la cima de un mazo: la cadena se oculta para que se vea el aviso.</summary>
    public bool DeckPeekInProgress { get; private set; }

    /// <summary>Aviso "X mira el mazo de Y" + preview de la carta de origen para los jugadores que NO son el dueño (el dueño ve su propia UI).</summary>
    internal void ShowDeckPeekMessageLocal(PlayerData p, int deckIndex, bool on, CardData source = null)
    {
        DeckPeekInProgress = on;
        if (on) DeckRearrangeUI.NextSourceName = source != null ? source.cardName : null; // título del panel: la carta que lo originó
        if (!on)
        {
            if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage();
            if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.HidePreview();
            return;
        }
        if (turnAnnouncerUI == null || p == null) return;
        if (IsLocalPlayer(p)) return;
        string deckName = deckIndex == (int)DeckType.Loot ? "Loot" : deckIndex == (int)DeckType.Treasure ? "Tesoros" : deckIndex == (int)DeckType.Monster ? "Monstruos" : deckIndex == (int)DeckType.Room ? "Habitaciones" : null;
        turnAnnouncerUI.ShowPersistentMessage(deckName != null ? $"{p.playerName} está eligiendo el orden del mazo de {deckName}" : $"{p.playerName} usa Sleight of Hand");
        if (source != null && CardPreviewUI.Instance != null) CardPreviewUI.Instance.ShowCardData(source, false, null);
    }

    private void UpdateDeckRearrangeTimeout()
    {
        if (_deckRearrange != null && GameClock.Now > _deckRearrange.deadline)
        {
            Debug.LogWarning("[GameManager] Sleight of Hand: tiempo agotado, se conserva el orden del mazo.");
            EndDeckRearrange();
        }
    }

    // ---------------------------------------------------------------- Yum Heart: prevenir la próxima instancia de daño

    /// <summary>Da el escudo al jugador o monstruo objetivo (dura hasta consumirse o hasta el final del turno).</summary>
    public void ApplyDamageShield(TargetSelection target)
    {
        if (target == null) return;
        if (target.targetType == TargetType.Player && target.targetPlayer != null)
        {
            target.targetPlayer.damageShield = true;
            OnDamageShieldChanged?.Invoke(target.targetPlayer, null, true);
        }
        else if (target.targetType == TargetType.Monster && target.targetMonsterCard != null)
        {
            target.targetMonsterCard.damageShield = true;
            OnDamageShieldChanged?.Invoke(null, target.targetMonsterCard, true);
        }
    }

    /// <summary>Si el monstruo tiene el escudo, lo consume y devuelve true (el daño se previene).</summary>
    public bool ConsumeMonsterDamageShield(CardData monster)
    {
        if (monster == null || !monster.damageShield) return false;
        monster.damageShield = false;
        OnDamageShieldChanged?.Invoke(null, monster, false);
        return true;
    }

    /// <summary>Al final del turno se pierden todos los escudos sin consumir ("en este turno").</summary>
    private void ClearAllDamageShields()
    {
        ClearHostHatShields(); // Host Hat: "este turno"
        foreach (var p in players)
        {
            if (p != null && p.damageShield)
            {
                p.damageShield = false;
                OnDamageShieldChanged?.Invoke(p, null, false);
            }
        }
        if (MonsterSlotManager.Instance != null)
        {
            foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
            {
                if (slot == null || !slot.HasMonster()) continue;
                var m = slot.GetMonsterData();
                if (m != null) m.damageInstanceCap = 0; // The Hierophant: dura solo este turno
                if (m != null && m.damageShield)
                {
                    m.damageShield = false;
                    OnDamageShieldChanged?.Invoke(null, m, false);
                }
            }
        }
    }

    internal void Network_MirrorDamageShield(PlayerData p, CardData monster, bool on)
    {
        if (p != null) p.damageShield = on;
        if (monster != null) monster.damageShield = on;
        OnDamageShieldChanged?.Invoke(p, monster, on);
    }

    /// <summary>
    /// Aplica un bonus temporal de ataque a un jugador o monstruo (objetivo ya resuelto por
    /// TargetingManager), válido hasta el final del turno actual. Usado por GrantTemporaryAttackEffect.
    /// </summary>
    /// <summary>The Empress: +N a las tiradas de dado de 'player' hasta el final del turno.</summary>
    /// <summary>Dagaz: 'player' previene los próximos 'amount' puntos de daño este turno.</summary>
    public void AddDamagePrevention(PlayerData player, int amount)
    {
        if (player == null || amount <= 0) return;
        player.damagePrevention += amount;
        OnPlayerLootStateChanged?.Invoke(player);
    }

    /// <summary>Guppy's Paw: previene la próxima instancia de hasta 'cap' de daño que 'player' fuera a recibir este turno.</summary>
    public void AddDamageInstanceCap(PlayerData player, int cap)
    {
        if (player == null || cap <= 0) return;
        player.damageInstanceCap = Mathf.Max(player.damageInstanceCap, cap);
        OnPlayerLootStateChanged?.Invoke(player);
    }

    /// <summary>Servidor: contadores de un objeto cambiados (The Dead Cat, The Bone...). El bridge los replica.</summary>
    internal void Network_MirrorItemCounters(PlayerData owner, int cardId, int counters)
    {
        if (owner == null) return;
        CardData item = owner.activeItems.Find(c => c != null && c.cardId == cardId) ?? owner.passiveItems.Find(c => c != null && c.cardId == cardId);
        if (item == null) return;
        item.counters = counters;
        OnItemCountersChanged?.Invoke(owner, item);
    }

    public void AddTempRollBonus(PlayerData player, int amount, CardData source = null)
    {
        if (player == null || amount == 0) return;
        player.tempRollBonus += amount;
        if (player.tempRollBuffs == null) player.tempRollBuffs = new List<KeyValuePair<CardData, int>>();
        player.tempRollBuffs.Add(new KeyValuePair<CardData, int>(source, amount));
        OnPlayerLootStateChanged?.Invoke(player); // sincroniza el indicador (dado verde +X) a todos los clientes
    }

    public void ApplyTemporaryAttackBuff(TargetSelection target, int amount)
    {
        if (target == null || amount == 0) return;
        if (target.targetType == TargetType.Player && target.targetPlayer != null)
        {
            target.targetPlayer.attackDamage += amount;
            target.targetPlayer.tempAttackBonus += amount;
            OnPlayerLootStateChanged?.Invoke(target.targetPlayer); // sincroniza el indicador (espada roja +X)
            _pendingTempAttackBuffs.Add(new TemporaryAttackBuff { targetPlayer = target.targetPlayer, amount = amount });
            OnPlayerAttackChanged?.Invoke(target.targetPlayer, target.targetPlayer.attackDamage);
        }
        else if (target.targetType == TargetType.Monster && target.targetMonsterCard != null)
        {
            target.targetMonsterCard.attackDamage += amount;
            _pendingTempAttackBuffs.Add(new TemporaryAttackBuff { targetMonsterCard = target.targetMonsterCard, amount = amount });
            OnMonsterAttackChanged?.Invoke(target.targetMonsterCard);
            if (MonsterSlotManager.Instance != null) MonsterSlotManager.Instance.RefreshAttackDisplay(target.targetMonsterCard);
        }
    }

    /// <summary>
    /// Revierte todos los buffs de ataque temporales pendientes. Llamado desde
    /// ProcessEndTurnEffects, una vez por final de turno (cualquier jugador).
    /// </summary>
    private void RevertTemporaryAttackBuffs()
    {
        if (_pendingTempAttackBuffs.Count == 0) return;
        foreach (var buff in _pendingTempAttackBuffs)
        {
            if (buff.targetPlayer != null)
            {
                buff.targetPlayer.attackDamage -= buff.amount;
                buff.targetPlayer.tempAttackBonus -= buff.amount;
                OnPlayerLootStateChanged?.Invoke(buff.targetPlayer);
                OnPlayerAttackChanged?.Invoke(buff.targetPlayer, buff.targetPlayer.attackDamage);
            }
            else if (buff.targetMonsterCard != null)
            {
                buff.targetMonsterCard.attackDamage -= buff.amount;
                OnMonsterAttackChanged?.Invoke(buff.targetMonsterCard);
                if (MonsterSlotManager.Instance != null) MonsterSlotManager.Instance.RefreshAttackDisplay(buff.targetMonsterCard);
            }
        }
        _pendingTempAttackBuffs.Clear();
    }

    /// <summary>
    /// Modifica la vida de un jugador
    /// </summary>
    /// <summary>Daño que de verdad causó el último ChangePlayerHealth (ya reducido/prevenido; sin recortar por la vida que quedaba). 0 si no hubo.</summary>
    internal int LastDamageDealt { get; private set; }

    public void ChangePlayerHealth(PlayerData player, int amount, bool preventable = true, bool countsAsDamage = true)
    {
        LastDamageDealt = 0;
        if (player == null) return;
        if (_roundOneDead.Contains(player.playerId)) return; // primera ronda: aún no "revivió", nada lo afecta
        // Daddy Haunt (+1) / Dry Baby (se reduce a 1): cambian cada instancia de daño (no los costos de vida)
        if (amount < 0 && preventable && countsAsDamage) amount = -ModifiedDamageTaken(player, -amount);
        // Mom's Bra: la próxima instancia de daño se reduce a 1
        if (amount < -1 && preventable && countsAsDamage && player.damageReduceTo1 && !NetworkPrototypeHelper.IsRemoteClient)
        {
            LogPrevention($"el daño a {LogName(player)} se reduce a 1 ({LogCardName("Mom's Bra")})");
            amount = -1;
            player.damageReduceTo1 = false;
            OnPlayerLootStateChanged?.Invoke(player);
        }
        else if (amount < 0 && preventable && countsAsDamage && player.damageReduceTo1 && !NetworkPrototypeHelper.IsRemoteClient)
        {
            player.damageReduceTo1 = false; // instancia de 1: se gasta igual
            OnPlayerLootStateChanged?.Invoke(player);
        }
        // Dagaz: previene los próximos N puntos de daño (solo esa cantidad, no la instancia entera)
        if (amount < 0 && preventable && player.damagePrevention > 0)
        {
            int absorb = Mathf.Min(-amount, player.damagePrevention);
            player.damagePrevention -= absorb;
            amount += absorb;
            LogPrevention($"se previene{(absorb > 1 ? "n" : "")} {absorb} de daño a {LogName(player)}");
            OnDamagePreventionAbsorbed(player, absorb); // Host Hat: al prevenir, 1 de daño a otro jugador
            OnPlayerLootStateChanged?.Invoke(player);
            if (amount >= 0) return;
        }
        // Yum Heart: previene la próxima instancia de DAÑO (no aplica a pagar vida como costo ni a curar)
        if (amount < 0 && preventable && player.damageShield)
        {
            player.damageShield = false;
            OnDamageShieldChanged?.Invoke(player, null, false);
            LogPrevention($"se previene el daño a {LogName(player)}");
            return;
        }

        // Guppy's Paw: previene la próxima instancia de hasta N de daño (el escudo se gasta aunque prevenga menos)
        if (amount < 0 && preventable && player.damageInstanceCap > 0)
        {
            int capAbs = Mathf.Min(-amount, player.damageInstanceCap);
            amount += capAbs;
            player.damageInstanceCap = 0;
            LogPrevention($"se previene{(capAbs > 1 ? "n" : "")} {capAbs} de daño a {LogName(player)}");
            OnPlayerLootStateChanged?.Invoke(player);
            if (amount >= 0) return;
        }
        // The Dead Cat: mientras tenga contadores, remueve tantos como el daño y previene esa cantidad
        if (amount < 0 && preventable && !NetworkPrototypeHelper.IsRemoteClient)
        {
            foreach (var cat in player.passiveItems)
            {
                if (cat == null || !cat.preventsDamageWithCounters || cat.counters <= 0) continue;
                int absorb = Mathf.Min(-amount, cat.counters);
                cat.counters -= absorb;
                amount += absorb;
                LogPrevention($"{LogCard(cat)} previene {absorb} de daño a {LogName(player)}");
                OnItemCountersChanged?.Invoke(player, cat);
                OnPassiveItemTriggered?.Invoke(player, cat); // aviso con la carta para todos
                if (cat.counters <= 0) { var emptyCat = cat; var catOwner = player; RunAfterDelay(0.8f, () => DiscardOwnedItem(catOwner, emptyCat)); } // sin contadores: se descarta
                if (amount >= 0) break;
            }
            if (amount >= 0) return;
        }

        if (amount < 0 && preventable && TryBeginDamageReplacement(player, -amount)) return; // Guppy's Hairball: el daño se retiene hasta resolver la tirada
        // Holy Card: "la próxima vez que fuera a morir este turno, previene la muerte" (queda con 1♥; si es su turno, el turno termina)
        if (amount < 0 && player.health > 0 && player.health + amount <= 0 && player.holyCardShield && (preventable || _noDamageReplacement > 0))
        {
            amount = ApplyHolyCard(player, amount);
            if (amount >= 0) return;
        }
        // Broken Ankh: "cuando fueras a morir": la muerte se retiene hasta resolver su tirada (también tras el daño ya reducido por un Hairball)
        if (amount < 0 && player.health > 0 && player.health + amount <= 0 && _noDeathReplacement == 0 && (preventable || _noDamageReplacement > 0)
            && TryBeginDeathReplacement(player, -amount)) return;

        int oldHealth = player.health;
        if (amount < 0) LastDamageDealt = -amount;
        player.health += amount;

        // Asegurar que la vida no sea negativa
        if (player.health < 0)
            player.health = 0;

        // Debug.Log($"[GameManager] {player.playerName} vida: {oldHealth} → {player.health}");

        // Disparar eventos
        OnPlayerHealthChanged?.Invoke(player, player.health);

        if (amount < 0)
            OnPlayerDamaged?.Invoke(player);

        // "Cada vez que recibas daño..." (Fanny Pack): cuenta también pagar vida como costo (decisión del usuario), con el jugador aún vivo
        if (countsAsDamage && amount < 0 && player.health > 0 && player.health < oldHealth && !NetworkPrototypeHelper.IsRemoteClient)
        {
            FireTrigger(TriggerEvent.OnTakeDamage, player, new TriggerContext { amount = oldHealth - player.health });
            CheckAbaddonAfterDamage(player); // Abaddon: muere al instante, sin pasar por la cadena
        }
        // Daño letal: solo los efectos que se disparan con CUALQUIER instancia de daño (Curse of the Tower) entran igual en la cadena
        else if (countsAsDamage && amount < 0 && player.health <= 0 && oldHealth > 0 && !NetworkPrototypeHelper.IsRemoteClient)
            FireTrigger(TriggerEvent.OnTakeDamage, player, new TriggerContext { amount = Mathf.Max(oldHealth, -amount), lethal = true }); // el daño completo del golpe (Cambion Conception)
        // Head of the Keeper: quien causó este daño gana 1¢ (y 2¢ más si lo mató)
        if (countsAsDamage && amount < 0 && player.health < oldHealth && !NetworkPrototypeHelper.IsRemoteClient)
            HeadOfKeeperPlayerHit(player, player.health <= 0 && oldHealth > 0);

        // Verificar muerte. Solo en la TRANSICIÓN vivo -> muerto (oldHealth > 0): un jugador que
        // ya está muerto (0 de vida hasta el final del turno) y recibe más daño NO vuelve a
        // morir — antes cada bomba extra repetía las penalizaciones y el trigger de Lazarus'
        // Rags (que robó 2 tesoros).
        if (player.health <= 0 && oldHealth > 0)
        {
            if (player == GetCurrentPlayer()) _activeDiedThisTurn = true;
            OnGusHelperDied(player); // Gus: un unido muerto ya no ataca
            RevertGlitchOnDeath(player); // Glitch: vuelve a ser él mismo
            if (!_deathOrderQueue.Contains(player)) _deathOrderQueue.Add(player); // orden de penalizaciones: activo primero, luego en orden de turno
            OnPlayerDied?.Invoke(player);
            AddBonusSoulCounter(BonusSoulCondition.DeathCounters); // Soul of Wrath
            FireOtherPlayerDeathTriggers(player); // The Left Hand...
            FireTrigger(TriggerEvent.OnOwnerDeath, player); // Baby Haunt: se da a otro jugador antes de las penalizaciones
            FireAnyPlayerDeathTriggers();         // Bloody Penny...
            if (_deckRearrange != null && _deckRearrange.player == player) EndDeckRearrange(); // murió mirando el mazo: se cancela sin cambios
            // Al morir, la habilidad del personaje queda gastada hasta que vuelva a ser SU turno
            // (ResetLootStateForTurn la recarga al inicio de su próximo turno).
            player.characterAbilityReady = false;
            DeactivateAllActiveItems(player);
            OnPlayerLootStateChanged?.Invoke(player);
            // Debug.Log($"[GameManager] {player.playerName} ha muerto!");
            // Si la muerte no ocurrió en combate, aplicar penalizaciones aquí.
            // En combate ya se gestionan penalizaciones dentro del flujo de combate.
            if (!isInCombat || player != combatPlayer)
            {
                StartCoroutine(DeathOutsideCombatRoutine(player));
            }
        }
    }

    /// <summary>Daño que recibe 'player' tras sus objetos: primero los "+N" (Daddy Haunt) y luego los "se reduce a N" (Dry Baby).</summary>
    private int ModifiedDamageTaken(PlayerData player, int dmg)
    {
        if (player == null || dmg <= 0) return dmg;
        int result = dmg;
        CardData bonusItem = null, capItem = null;
        foreach (var it in OwnedItems(player))
            if (it.damageTakenBonus != 0) { result += it.damageTakenBonus; bonusItem = it; }
        int cap = 0;
        foreach (var it in OwnedItems(player))
            if (it.damageTakenSetTo > 0 && (cap == 0 || it.damageTakenSetTo < cap)) { cap = it.damageTakenSetTo; capItem = it; }
        if (cap > 0 && result > cap) result = cap; else capItem = null;
        result = Mathf.Max(0, result);
        if (!NetworkPrototypeHelper.IsRemoteClient)
        {
            if (bonusItem != null) OnPassiveItemTriggered?.Invoke(player, bonusItem);
            if (capItem != null) OnPassiveItemTriggered?.Invoke(player, capItem);
        }
        return result;
    }

    // Regla: en la PRIMERA ronda todos empiezan muertos (sin vida, objetos descargados) y reviven al empezar su turno,
    // así otros jugadores no los afectan antes de que les toque. Después se juega con las reglas normales.
    private readonly HashSet<int> _roundOneDead = new HashSet<int>();
    public bool IsInRoundOneDeath(PlayerData p) => p != null && _roundOneDead.Contains(p.playerId);

    private void ApplyRoundOneDeath()
    {
        // Solo el servidor decide: los clientes reciben vida y objetos por los eventos espejados (si lo aplicaran ellos también, podían pisar la resurrección que ya les llegó)
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var p in players)
        {
            if (p == null) continue;
            _roundOneDead.Add(p.playerId);
            p.health = 0;
            OnPlayerHealthChanged?.Invoke(p, 0);
            DeactivateAllActiveItems(p); // eternos desactivados
        }
    }

    /// <summary>
    /// Reenvía a los clientes el estado "muerto" de quienes aún no tuvieron su primer turno. Los avisos del arranque
    /// de la partida pueden llegar antes de que el cliente termine su setup (y se pierden o los pisa), así que se repite
    /// cuando la partida ya está en marcha (fases Robo/Acción). Es idempotente.
    /// </summary>
    private void ResyncRoundOneDeath()
    {
        if (_roundOneDead.Count == 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var p in players)
        {
            if (p == null || !_roundOneDead.Contains(p.playerId)) continue;
            OnPlayerHealthChanged?.Invoke(p, 0);
            foreach (var item in p.activeItems)
            {
                if (item == null || item.cardType != CardType.Treasure || item.isPassive) continue;
                OnItemStateChanged?.Invoke(p, item);
            }
        }
    }

    private void ReviveFromRoundOne(PlayerData p)
    {
        if (p == null || !_roundOneDead.Remove(p.playerId)) return;
        p.health = p.maxHealth;
        OnPlayerHealthChanged?.Invoke(p, p.health);
        // Todos los objetos activos aparecen cargados, incluidos los que "recargan al final del turno"
        bool any = false;
        foreach (var item in p.activeItems)
        {
            if (item == null || item.cardType != CardType.Treasure || item.isPassive || item.isReady) continue;
            item.isReady = true;
            any = true;
            OnItemRecharged?.Invoke(p, item);
            OnItemStateChanged?.Invoke(p, item);
        }
        if (any) { RefreshBoardItems(p); OnItemsChanged?.Invoke(p); }
    }

    /// <summary>
    /// Al morir un jugador, todos sus objetos ACTIVOS quedan desactivados (tapeados). Se recargan por
    /// las vías normales: al inicio de su próximo turno, o al final de su próximo turno los que dicen
    /// "al final de tu turno, recarga esto" (el final del turno en que murió NO los recarga).
    /// </summary>
    private void DeactivateAllActiveItems(PlayerData p)
    {
        if (p == null) return;
        bool any = false;
        foreach (var item in p.activeItems)
        {
            if (item == null || item.cardType != CardType.Treasure || item.isPassive || !item.isReady || item.itemActivationType == ItemActivationType.PaidActive) continue; // los de paga nunca se descargan
            item.isReady = false;
            any = true;
            OnItemStateChanged?.Invoke(p, item); // se sincroniza a los demás clientes
        }
        if (any && UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var board) && board != null)
        {
            board.ForceRefreshItems();
        }
    }

    /// <summary>
    /// Muerte fuera de combate (p.ej. una bomba): paga penalizaciones y, si murió el jugador
    /// del turno, el turno termina (igual que cuando muere en combate).
    /// </summary>
    private System.Collections.IEnumerator DeathOutsideCombatRoutine(PlayerData player)
    {
        bool wasActive = GetCurrentPlayer() == player; // solo termina el turno si murió en SU turno (no si paga tarde y ya empezó su turno siguiente)
        int serial = _turnSerial;
        yield return StartCoroutine(ApplyDeathPenaltiesRoutine(player));

        if (wasActive && serial == _turnSerial && GetCurrentPlayer() == player && !isInCombat)
        {
            // Esperar a que se libere cualquier bloqueo transitorio (targeting, pagos pendientes)
            float waited = 0f;
            while (waited < 10f && (isInCombat || (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)))
            {
                waited += GameClock.DeltaTime;
                yield return null;
            }
            if (GetCurrentPlayer() == player) EndCurrentTurn();
        }
    }

    /// <summary>
    /// Modifica las monedas de un jugador
    /// </summary>
    /// <summary>Un jugador PAGÓ monedas (compra, costo de un objeto o habitación, impuesto): suena "coininsert". Servidor → clientes.</summary>
    public event Action<PlayerData> OnCoinsPaid;

    /// <summary>Pago de monedas: las resta como siempre y avisa del pago (sonido).</summary>
    public void PayCoins(PlayerData player, int amount)
    {
        if (player == null || amount <= 0) return;
        ChangePlayerCoins(player, -amount);
        if (!NetworkPrototypeHelper.IsRemoteClient) OnCoinsPaid?.Invoke(player);
    }

    public void Network_MirrorCoinsPaid(int playerIndex) { if (playerIndex >= 0 && playerIndex < players.Count) OnCoinsPaid?.Invoke(players[playerIndex]); }

    public void ChangePlayerCoins(PlayerData player, int amount)
    {
        if (player == null) return;
        if (amount > 0 && _giftingCoins == 0 && TryEqualityGain(player, amount)) return; // Equality: en su lugar cada jugador gana esa cantidad
        if (amount > 0 && TryBeginCoinReplacement(player, amount)) return; // Poker Chip: la ganancia se retiene hasta decidir la cantidad final
        if (amount > 0 && TryCoinsToCounters(player, amount)) return;     // Bum-Bo!: sube de nivel en vez de ganar monedas

        int oldCoins = player.coins;
        player.coins += amount;

        // Asegurar que las monedas no sean negativas
        if (player.coins < 0)
            player.coins = 0;

        Debug.Log($"[GameManager][DIAG] ChangePlayerCoins: {player.playerName}#{player.playerId} monedas {oldCoins} -> {player.coins} (amount={amount}), IsServer={(NetworkGameBridge.Instance != null ? NetworkGameBridge.Instance.IsServer.ToString() : "sin red")}");

        // Si se ganan monedas, preparar animación visual hacia el icono del jugador
        bool gained = amount > 0;
        if (gained && UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerStats(player.playerId, out var stats) && stats != null)
        {
            // Suprimir el pulso inmediato para que el pulso ocurra al llegar las monedas animadas
            stats.SuppressNextCoinsPulse();
        }

        OnPlayerCoinsChanged?.Invoke(player, player.coins);
        if (gained) FireCoinGainTrigger(player, amount); // Trinkets (Counterfeit Penny...): su efecto entra como siguiente eslabón

        // Disparar animación de monedas: si estamos esperando a que llegue una carta de Loot al descarte,
        // posponer la animación hasta que termine AnimateCardToDiscardRoutine
        if (gained && CoinGainAnimator.Instance != null && _suppressCoinGainAnim == 0)
        {
            if (pendingCoinWaitForDiscard)
            {
                // Guardar datos y no lanzar todavía
                pendingCoinPlayer = player;
                pendingCoinAmount = amount;
            }
            else
            {
                // Si se requiere un pequeño delay (p.ej. para que la pila de descarte actualice su top card), usar corrutina
                if (pendingCoinShouldDelay)
                {
                    StartCoroutine(PlayCoinAnimDelayed(player, amount, pendingCoinAnimStartScreenPos, 0.08f));
                }
                else
                {
                    if (pendingCoinAnimStartScreenPos.HasValue)
                    {
                        CoinGainAnimator.Instance.PlayCoinGain(player, amount, pendingCoinAnimStartScreenPos.Value);
                    }
                    else
                    {
                        CoinGainAnimator.Instance.PlayCoinGain(player, amount);
                    }
                }
            }
        }
        // Limpiar origen/flags pendientes
        pendingCoinAnimStartScreenPos = null;
        pendingCoinShouldDelay = false;
    }

    /// <summary>
    /// Otorga monedas y anima el origen desde la pila de descarte de Loot (si está registrada).
    /// </summary>
    public void ChangePlayerCoinsFromLoot(PlayerData player, int amount)
    {
        pendingCoinAnimStartScreenPos = TryGetDiscardPileScreenCenter(CardType.Loot);
        // Esperar explícitamente a que la carta usada llegue al descarte antes de lanzar las monedas
        pendingCoinWaitForDiscard = true;
        pendingCoinPlayer = player;
        pendingCoinAmount = amount;
        ChangePlayerCoins(player, amount);
    }

    /// <summary>
    /// Otorga monedas y anima el origen desde el monstruo (slot) indicado.
    /// </summary>
    public void ChangePlayerCoinsFromMonster(PlayerData player, int amount, MonsterSlot slot)
    {
        pendingCoinAnimStartScreenPos = TryGetMonsterSlotScreenCenter(slot);
        ChangePlayerCoins(player, amount);
    }

    private Vector2? TryGetDiscardPileScreenCenter(CardType type)
    {
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetDiscardPile(type, out var pile) && pile != null)
        {
            // Priorizar UI Image
            if (pile.uiImage != null)
            {
                var rect = pile.uiImage.rectTransform;
                return WorldToScreenPoint(rect.TransformPoint(rect.rect.center));
            }
            // Si es worldRenderer, usar su bounds center
            if (pile.worldRenderer != null)
            {
                return WorldToScreenPoint(pile.worldRenderer.bounds.center);
            }
        }
        // Fallback: buscar en escena una DiscardPileUI marcada como pila de descarte del tipo solicitado
        var allPiles = GameObject.FindObjectsByType<DiscardPileUI>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID);
        foreach (var p in allPiles)
        {
            if (p != null && p.isDiscardPile && p.pileType == type)
            {
                if (p.uiImage != null)
                {
                    var rect = p.uiImage.rectTransform;
                    return WorldToScreenPoint(rect.TransformPoint(rect.rect.center));
                }
                if (p.worldRenderer != null)
                {
                    return WorldToScreenPoint(p.worldRenderer.bounds.center);
                }
            }
        }
        return null;
    }

    private Vector2? TryGetMonsterSlotScreenCenter(MonsterSlot slot)
    {
        if (slot == null) return null;
        // Intentar obtener el objeto visual del monstruo
        var obj = slot.GetMonsterObject();
        Vector3 world = obj != null ? obj.transform.position : slot.transform.position;
        return WorldToScreenPoint(world);
    }

    private Vector2 WorldToScreenPoint(Vector3 world)
    {
        Camera cam = null;
        // Intentar obtener la cámara del Canvas del animationLayer
        if (animationLayer != null)
        {
            var canvas = animationLayer.GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                cam = canvas.worldCamera;
            }
        }
        if (cam == null) cam = Camera.main;
        return (Vector2)UnityEngine.RectTransformUtility.WorldToScreenPoint(cam, world);
    }

    private IEnumerator PlayCoinAnimDelayed(PlayerData player, int amount, Vector2? startPos, float delay)
    {
        // Esperar final del frame + delay opcional
        yield return new WaitForEndOfFrame();
        if (delay > 0f) yield return new WaitForSeconds(delay);
        if (CoinGainAnimator.Instance == null) yield break;
        if (startPos.HasValue)
            CoinGainAnimator.Instance.PlayCoinGain(player, amount, startPos.Value);
        else
            CoinGainAnimator.Instance.PlayCoinGain(player, amount);
    }

    /// <summary>
    /// Agrega un alma al jugador (carta de tipo Soul)
    /// </summary>
    public void CollectSoul(PlayerData player, CardData soul)
    {
        if (player == null || soul == null) return;

        if (soul.cardType != CardType.Soul)
        {
            Debug.LogWarning($"[GameManager] {soul.cardName} no es un alma!");
            return;
        }

        player.activeItems.Add(soul);
        OnSoulCollected?.Invoke(player, soul);

        // Debug.Log($"[GameManager] {player.playerName} recolectó alma: {soul.cardName}");

        // Verificar condición de victoria
        int soulCount = player.activeItems.FindAll(c => c.cardType == CardType.Soul).Count;
        if (soulCount >= soulsToWin)
        {
            DeclareWinner(player);
            // Debug.Log($"[GameManager] ¡{player.playerName} ha ganado con {soulCount} almas!");
        }
    }

    /// <summary>
    /// Convierte un objeto que el jugador YA controla (ej: The Bone al gastar 5 contadores) en un
    /// alma, perdiendo todas sus habilidades. A diferencia de CollectSoul, NO se agrega a
    /// activeItems (ya está ahí) — solo se muta el tipo y se limpia lo que lo hacía un objeto.
    /// </summary>
    public void ConvertItemToSoul(PlayerData owner, CardData item)
    {
        if (owner == null || item == null) return;
        if (item.cardType == CardType.Soul) return; // ya es alma, evitar doble conteo
        if (SoulGainBlocked) { ShowLocalHint("All Hallows' Eve: no se puede ganar el alma"); return; } // sigue siendo objeto

        item.cardType = CardType.Soul;
        item.abilities.Clear();
        item.passiveModifiers.Clear();
        item.itemActivationType = ItemActivationType.Passive;
        item.counters = 0;
        // Vuelve a su orientación normal (si estaba tapeada por "Pon un contador" no debe quedar
        // girada: ya no tiene habilidades que recargar).
        item.isReady = true;

        // El alma cuenta de verdad: player.souls es lo que lee la UI de almas (y el mirror de
        // red SoulCollectedClientRpc lo replica en los demás clientes) — antes solo se disparaba
        // el evento, sin sumar nada, así que el contador de almas nunca subía.
        AddSouls(owner, 1, item);

        if (owner.souls >= soulsToWin) DeclareWinner(owner);
    }

    /// <summary>
    /// Cura al jugador (agrega vida)
    /// </summary>
    public void HealPlayer(PlayerData player, int amount)
    {
        ChangePlayerHealth(player, Mathf.Abs(amount));
    }

    /// <summary>
    /// Daña al jugador (resta vida)
    /// </summary>
    public void DamagePlayer(PlayerData player, int amount)
    {
        ChangePlayerHealth(player, -Mathf.Abs(amount));
    }

    /// <summary>
    /// Agrega una cantidad de almas al jugador y notifica a la UI. sourceMonster: el monstruo
    /// cuya derrota otorgó estas almas (si aplica). Se guarda en player.soulCards para poder
    /// mostrarlo luego al hacer click en el icono de almas — estos monstruos NO van al
    /// descarte (ver MonsterSlotManager.DefeatMonster: solo se descartan los que NO otorgan
    /// almas).
    /// </summary>
    public void AddSouls(PlayerData player, int count, CardData sourceMonster = null)
    {
        if (player == null || count <= 0) return;
        if (SoulGainBlocked) { ShowLocalHint("All Hallows' Eve: los jugadores no pueden ganar almas"); return; }

        int previousSouls = player.souls;
        player.souls += count;
        // Debug.Log($"[GameManager] AddSouls: {player.playerName} recibió {count} almas. Total: {previousSouls} -> {player.souls}");

        bool hadCard = HasSoulCard(player, sourceMonster);
        AddSoulCardIfNew(player, sourceMonster);
        // Mom! (2 almas en una carta): la carta vale más de un alma
        int extra = hadCard ? count : count - 1;
        if (sourceMonster != null && extra > 0) AddExtraSouls(player, sourceMonster.cardId, extra);

        for (int i = 0; i < count; i++)
        {
            // Debug.Log($"[GameManager] Invocando OnSoulCollected para {player.playerName} (evento {i+1}/{count})");
            OnSoulCollected?.Invoke(player, sourceMonster);
        }
        FireHaunted(player); // Haunted!: salta su próximo turno
        // Cualquier alma (monstruos incluidos, antes solo las almas globales revisaban la victoria): 4 almas = gana
        if (!NetworkPrototypeHelper.IsRemoteClient && player.souls >= soulsToWin && _declaredWinnerId < 0)
            StartCoroutine(DeclareWinnerWhenSettled(player));
        else if (sourceMonster != null && sourceMonster.soulGainMostSoulsWins) FireMomsHeartWin(player); // Mom's Heart!
    }

    private int _declaredWinnerId = -1;

    /// <summary>Servidor/offline: declara al ganador una sola vez (los clientes lo reciben por el evento).</summary>
    internal void DeclareWinner(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient || _declaredWinnerId >= 0) return;
        _declaredWinnerId = p.playerId;
        OnPlayerWon?.Invoke(p);
    }

    /// <summary>Espera a que el alma termine de volar (o la animación de alma global) y declara la victoria.</summary>
    private System.Collections.IEnumerator DeclareWinnerWhenSettled(PlayerData p)
    {
        float end = GameClock.Now + 4f;
        while ((SoulFlightActive || _bonusSoulAwarding) && GameClock.Now < end) yield return null;
        yield return new WaitForSecondsRealtime(0.3f);
        if (p != null && p.souls >= soulsToWin) DeclareWinner(p);
    }

    /// <summary>
    /// Agrega card a player.soulCards si no está ya (comparando por cardId, no por referencia:
    /// las cartas reconstruidas en el cliente vía ResolveCard(cardId) son siempre instancias
    /// nuevas, así que comparar por referencia nunca detectaría un duplicado ahí). Limitación
    /// conocida y aceptada: si el mismo TIPO de monstruo (mismo cardId) otorga almas dos veces
    /// en la partida, la lista solo muestra una entrada — el registro de cartas no distingue
    /// instancias individuales del mismo tipo, solo el tipo en sí. No afecta el conteo real de
    /// almas (player.souls), solo esta lista de visualización.
    /// </summary>
    private static bool HasSoulCard(PlayerData player, CardData card)
    {
        if (player == null || card == null || player.soulCards == null) return false;
        foreach (var existing in player.soulCards) if (existing != null && existing.cardId == card.cardId) return true;
        return false;
    }

    private static void AddExtraSouls(PlayerData player, int cardId, int n)
    {
        if (player == null) return;
        if (player.extraSoulsOnCard == null) player.extraSoulsOnCard = new System.Collections.Generic.Dictionary<int, int>(); // los PlayerData serializados por Unity no corren el inicializador
        player.extraSoulsOnCard.TryGetValue(cardId, out int cur);
        player.extraSoulsOnCard[cardId] = cur + n;
    }

    /// <summary>Si la carta de alma vale más de un alma (Mom!), quita una de sus almas de más y devuelve true (la carta se queda).</summary>
    internal static bool ConsumeExtraSoul(PlayerData player, CardData card)
    {
        if (player == null || card == null || player.extraSoulsOnCard == null) return false;
        if (!player.extraSoulsOnCard.TryGetValue(card.cardId, out int cur) || cur <= 0) return false;
        if (cur <= 1) player.extraSoulsOnCard.Remove(card.cardId); else player.extraSoulsOnCard[card.cardId] = cur - 1;
        return true;
    }

    private void AddSoulCardIfNew(PlayerData player, CardData card)
    {
        if (player == null || card == null) return;
        foreach (var existing in player.soulCards)
        {
            if (existing != null && existing.cardId == card.cardId) return;
        }
        player.soulCards.Add(card);
    }

    /// <summary>
    /// Obtiene el número de almas necesarias para ganar
    /// </summary>
    public int GetSoulsToWin()
    {
        return soulsToWin;
    }

    /// <summary>
    /// Obtiene el límite máximo de cartas en mano
    /// </summary>
    /// <summary>Mano máxima de 'p' al final de su turno: la normal, o la menor que imponga una maldición (Curse of Tiny Hands: 2).</summary>
    public int MaxHandSizeFor(PlayerData p)
    {
        int n = maxHandSize;
        if (p != null)
        {
            foreach (var c in p.passiveItems) if (c != null && c.handSizeLimit > 0) n = Mathf.Min(n, c.handSizeLimit);
            foreach (var c in p.activeItems) if (c != null && c.handSizeLimit > 0) n = Mathf.Min(n, c.handSizeLimit);
        }
        return n;
    }

    public int GetMaxHandSize()
    {
        return maxHandSize;
    }

    #region Combat System (Looped until death)

    /// <summary>
    /// Inicia un combate contra un monstruo y bloquea otras acciones hasta que uno muera.
    /// Reduce en 1 el número de ataques disponibles del jugador en este turno.
    /// </summary>
    public bool BeginCombat(PlayerData player, MonsterSlot slot)
    {
        if (player == null || slot == null || !slot.HasMonster()) return false;
        if (IsMonsterDying(slot.GetMonsterData())) return false; // muerto esperando su efecto al morir
        if (SlotCannotBeAttacked(slot, hint: true))
        {
            // Stoney salió al atacar el mazo: ese ataque se pierde
            if (_combatIsDeckAttack && !isInCombat && players[currentPlayerIndex] == player && GetRemainingAttacks(player) > 0) ConsumeAttack(player, true);
            return false;
        }
        if (isInCombat)
        {
            Debug.LogWarning("[GameManager] Ya hay un combate en curso");
            return false;
        }
        if (players[currentPlayerIndex] != player)
        {
            Debug.LogWarning("[GameManager] Solo el jugador activo puede iniciar combate");
            return false;
        }
        if (Chain.IsRunning || Chain.IsResolving || Chain.IsWindowOpen || IsCardDecisionOpen) return false; // hay algo en la cadena: no se puede atacar hasta que se resuelva
        bool deckAttack = _combatIsDeckAttack;
        if (!deckAttack && ForcedAttackBlocksSlot(player, slot)) { DenyHint(ForcedAttackHint, player); return false; } // Monster Manual
        if (deckAttack ? GetRemainingAttacks(player) <= 0 : GetRemainingFreeAttacks(player) <= 0)
        {
            Debug.LogWarning("[GameManager] No tienes ataques restantes este turno (los extra de Big Spider solo valen contra el mazo)");
            PlayDeniedFor(player); // buzz para quien lo intentó (también un cliente remoto)
            return false;
        }
        if (!deckAttack && BlindRageBlocksOtherAttack(player)) return false; // Blind Rage: primero el mazo
        if (!deckAttack && TryInnerEyeBeforeAttack(player)) return false; // Blessing of the Inner Eye: primero mira el mazo; el ataque se declara al volver a elegir
        if (TaxBlocksAttack(player)) return false; // Tax for the Mighty: paga 2¢ a cada otro jugador (o no puede atacar)

        // Consumir un ataque
        ConsumeAttack(player, deckAttack);

        isInCombat = true;
        combatPlayer = player;
        combatSlot = slot;
        _combatRetargeted = false;
        _redCandleAfterHit.Clear(); // Red Candle: lo pendiente de un combate anterior no pasa a este
        combatAwaitingRoll = true;      // permitir que el jugador decida cuándo tirar
        combatIsRolling = false;
        combatRollRequested = false;
        PauseTurnTimer();
        Debug.Log($"[GameManager][DIAG] BeginCombat: isInCombat=true, jugador={player.playerName}, slot={slot.name}, turnTimerPauseCount={turnTimerPauseCount}");
        if (_forcedAttackMonster != null && IsForcedAttackMonster(slot.GetMonsterData())) ClearForcedAttack(); // Monster Manual / Boss Rush!: ya lo atacó
        OnCombatStarted?.Invoke(player, slot);
        FireTrigger(TriggerEvent.OnDeclareAttack, player); // Bob's Brain: entra en la cadena antes de la primera tirada
        FireMomsEyeShadow(player); // Mom's Eye Shadow: otro jugador puede elegir qué monstruo ataca
        // Pride: "cada vez que se declare un ataque sobre esta carta" (solo el monstruo atacado, en cada ataque)
        var declaredOn = slot.GetMonsterData();
        if (declaredOn != null) FireMonsterGlobalTriggers(TriggerEvent.OnDeclareAttack, player, null, new List<CardData> { declaredOn });
        OnAttackDeclaredOnRoomMonster(player, slot); // Gus: cada no activo tira; con 4-6 se une al ataque
        ApplySiblingRivalryOnDeclare(player, slot); // Sibling Rivalry: los marcados se unen a este ataque

        // Resaltar visualmente el monstruo en combate
        if (combatSlot != null)
        {
            // (el tinte azul se reemplazó por el icono de enfado: ShowCombatMarker, vía OnCombatStarted)
        }

        StartCoroutine(CombatRoutine());
        return true;
    }

    private System.Collections.IEnumerator CombatRoutine()
    {
        // Bucle: esperar a que el jugador solicite la tirada y resolver, hasta que uno muera
        while (isInCombat && combatPlayer != null && combatSlot != null && combatSlot.HasMonster())
        {
            // Capturar referencia al monstruo actual para detectar muerte/cambio
            var monsterBefore = combatSlot.CurrentMonster;
            if (monsterBefore == null)
                break;

            // Esperar a que el jugador pida tirar (permite jugar Loot/activar objetos antes de la tirada)
            // También despierta si el monstruo desaparece mientras se espera la tirada (una bomba/efecto lo mató entre tiradas):
            // antes el combate se quedaba abierto para siempre y bloqueaba el fin de turno.
            yield return new WaitUntil(() => (combatRollRequested && !combatIsRolling && !Chain.IsRunning && !IsCardDecisionOpen && _rollGlobalsPending == 0) // primero se resuelve lo que haya en la cadena (Bob's Brain, Cheese Grater)
                || combatSlot == null || !combatSlot.HasMonster() || (combatSlot.CurrentMonster != monsterBefore || IsMonsterDying(monsterBefore))
                || combatPlayer == null || combatPlayer.health <= 0 || _turnAbortRequested);
            if (_turnAbortRequested || !isInCombat) yield break; // Broken Ankh: el turno se cancela y termina por otra vía
            if (_combatRetargeted) { _combatRetargeted = false; continue; } // Mom's Eye Shadow: cambió el monstruo atacado (no murió)
            if (combatSlot == null || !combatSlot.HasMonster() || (combatSlot.CurrentMonster != monsterBefore || IsMonsterDying(monsterBefore)))
            {
                var gone = combatPlayer;
                EndCombat(monsterDefeated: true, playerDefeated: false);
                if (gone != null && gone.health <= 0) StartCoroutine(DeathOutsideCombatRoutine(gone));
                yield break;
            }
            if (combatPlayer == null || combatPlayer.health <= 0)
            {
                var dead = combatPlayer;
                if (dead != null)
                {
                    yield return StartCoroutine(ApplyDeathPenaltiesRoutine(dead));
                    EndCombat(monsterDefeated: false, playerDefeated: true);
                    EndCurrentTurn();
                }
                yield break;
            }
            combatRollRequested = false;
            combatAwaitingRoll = false;
            combatIsRolling = true;

            int? roll = null;
            ClearRollAttackBonus();
            _nextRollIsAttack = true;
            if (GusHasHelpers()) StartCoroutine(Busy(GusAttackRollsRoutine(value => { roll = value; }))); // Gus: también tiran los unidos, todas a la cadena a la vez
            else RollDice(6, (value) => { roll = value; }, combatPlayer);
            yield return new WaitUntil(() => roll.HasValue || !isInCombat || _turnAbortRequested);
            if (!roll.HasValue || _turnAbortRequested || !isInCombat) yield break;

            int rollValue = roll.Value;
            // Debug.Log($"[Combat] {combatPlayer.playerName} tiró {rollValue} contra {monsterBefore.cardName} (req {monsterBefore.diceRequirement}+)");

            // Primero se resuelven los efectos que dispara la tirada ("cada vez que un jugador saque un X": monstruos,
            // objetos...) y recién después se aplica el golpe / el daño del combate
            yield return null;
            while (_rollGlobalsPending > 0 || Chain.IsRunning || IsCardDecisionOpen || (_pendingDamageReplacements > 0 || _abaddonPending > 0) || _charEffectBusy > 0) yield return null;
            if (_turnAbortRequested || !isInCombat) yield break;
            // Disparador de combate propio del monstruo (tirada exacta: daña al atacante / se cura), también antes del golpe
            if (combatSlot != null && combatSlot.HasMonster() && combatSlot.CurrentMonster == monsterBefore && combatPlayer != null && combatPlayer.health > 0)
            {
                MonsterSlotManager.Instance.ProcessCombatRoll(combatSlot, combatPlayer, rollValue);
                yield return null;
                while (Chain.IsRunning || IsCardDecisionOpen || (_pendingDamageReplacements > 0 || _abaddonPending > 0)) yield return null;
                if (_turnAbortRequested || !isInCombat) yield break;
            }

            // La cadena de respuestas pudo matar al monstruo (p.ej. una bomba) o al propio jugador
            // ANTES de aplicar la tirada: el resultado ya no se aplica (sin daño al jugador).
            {
                var attacker = combatPlayer;
                bool monsterGone = combatSlot == null || !combatSlot.HasMonster() || (combatSlot.CurrentMonster != monsterBefore || IsMonsterDying(monsterBefore));
                if (monsterGone)
                {
                    EndCombat(monsterDefeated: true, playerDefeated: false);
                    // Si el atacante murió en la misma cadena, ya no hay combate: es una muerte normal
                    if (attacker != null && attacker.health <= 0) StartCoroutine(DeathOutsideCombatRoutine(attacker));
                    yield break;
                }
                if (attacker != null && attacker.health <= 0)
                {
                    if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.HidePreview();
                    yield return StartCoroutine(ApplyDeathPenaltiesRoutine(attacker));
                    EndCombat(monsterDefeated: false, playerDefeated: true);
                    EndCurrentTurn();
                    yield break;
                }
            }

            int hitReq = Mathf.Min(6, monsterBefore.diceRequirement + MonsterDiceBonusFor(monsterBefore));
            if (monsterBefore.diceGainOnAttackRoll > 0 && rollValue == monsterBefore.diceGainOnAttackRoll && !NetworkPrototypeHelper.IsRemoteClient) ApplyTempDiceBuff(monsterBefore, 1); // Imp: con un 3, +1 al dado hasta el final del turno
            if (monsterBefore.attackGainOnAttackRoll > 0 && rollValue == monsterBefore.attackGainOnAttackRoll && !NetworkPrototypeHelper.IsRemoteClient) // Bony: con un 1, +2 de ataque hasta el final del turno
                ApplyTemporaryAttackBuff(TargetSelection.ForMonster(monsterBefore), Mathf.Max(1, monsterBefore.attackGainOnAttackRollAmount));
            if (rollValue >= hitReq) // requisito máximo 6 (un d6 no saca 7) // Baby Haunt: +1 al dado de los monstruos en el turno de su dueño
            {
                // Hit al monstruo - la animación se maneja en DamageMonster()
                int hitDamage = combatPlayer.attackDamage + combatRollAttackBonus; // +ataque de esta tirada (Curved Horn...)
                ClearRollAttackBonus();
                // Carrion Queen: no recibe daño de combate con tiradas de ataque de 4 o 5
                if (monsterBefore.combatImmuneRollMin > 0 && rollValue >= monsterBefore.combatImmuneRollMin && rollValue <= Mathf.Max(monsterBefore.combatImmuneRollMin, monsterBefore.combatImmuneRollMax))
                    hitDamage = 0;
                var ownedBeforeHit = ItemsSnapshot(combatPlayer); // Brimstone & co.: los que tenía al golpear
                int splashN = OtherMonstersSplashCount(combatPlayer, rollValue, out var splashSrc); // Soy Milk / Mom's Knife: los que tiene AL golpear (no los de la recompensa)
                MonsterDamageSourceOverride = combatPlayer; // Splash Damage: el golpe de combate lo causa el atacante
                try { MonsterSlotManager.Instance.DamageMonster(combatSlot, hitDamage); }
                finally { MonsterDamageSourceOverride = null; }
                if (hitDamage > 0) OnMonsterCombatHit(monsterBefore, rollValue, combatPlayer); // Gluttony: con un 6, daño al de la izquierda; Lust: daño al atacante
                if (hitDamage > 0) FireCombatDamageTrigger(combatPlayer, ownedBeforeHit); // Brimstone: entra en la cadena (se puede responder, no cancelar)
                if (hitDamage > 0) FireMomsKnife(combatPlayer, monsterBefore, rollValue, splashN, splashSrc); // Mom's Knife: con un 6, 1 de daño a cada otro monstruo
                FlushRedCandleAfterHit(); // Red Candle: primero el daño de la tirada de ataque, luego su efecto
                yield return new WaitForSeconds(0.4f);
                yield return null;
                while ((_pendingDamageReplacements > 0 || _abaddonPending > 0) || Chain.IsRunning || IsCardDecisionOpen) yield return null;
                if (_turnAbortRequested || !isInCombat) yield break;

                // Si el monstruo murió, el slot se vaciará/rellenará en DefeatMonster()
                if (!combatSlot.HasMonster() || (combatSlot.CurrentMonster != monsterBefore || IsMonsterDying(monsterBefore)))
                {
                    var killer = combatPlayer;
                    EndCombat(monsterDefeated: true, playerDefeated: false);
                    // Su muerte lo mató también (Boom Fly: 1 de daño a cada jugador): la muerte ocurrió "en combate" y nadie la aplicaba
                    if (killer != null && killer.health <= 0) StartCoroutine(DeathOutsideCombatRoutine(killer));
                    yield break;
                }
                // El monstruo sigue vivo pero el golpe mató al atacante (Lust: 1 de daño al atacante cada vez que recibe daño de combate)
                if (combatPlayer != null && combatPlayer.health <= 0)
                {
                    if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.HidePreview();
                    yield return StartCoroutine(ApplyDeathPenaltiesRoutine(combatPlayer));
                    EndCombat(monsterDefeated: false, playerDefeated: true);
                    EndCurrentTurn();
                    yield break;
                }
            }
            else
            {
                // Fallo, el jugador recibe daño (Cod Worm: 0 de ataque base = no causa daño, salvo que algo le sume ataque)
                int monsterAtk = MonsterAttack(monsterBefore); // Gemini: +1 a 1 de vida
                // Horf: con tiradas de ataque de 2 su daño de combate aumenta en 1
                if (monsterAtk > 0 && monsterBefore.missRollValue > 0 && rollValue == monsterBefore.missRollValue) monsterAtk += monsterBefore.missRollExtraDamage;
                // Leaper: con tiradas de ataque de 1 su daño de combate es el doble
                if (monsterAtk > 0 && monsterBefore.missRollDouble > 0 && rollValue == monsterBefore.missRollDouble) monsterAtk *= 2;
                if (monsterAtk > 0 && InfamyBlocks(combatPlayer, rollValue)) monsterAtk = 0; // Infamy (1) / Placenta (4): sin daño de combate
                // Tape Worm: falló la tirada de ataque → 1 de daño a otro jugador (entra en la cadena antes del golpe del monstruo)
                if (FireTrigger(TriggerEvent.OnAttackMiss, combatPlayer))
                {
                    yield return null;
                    while ((_pendingDamageReplacements > 0 || _abaddonPending > 0) || Chain.IsRunning || IsCardDecisionOpen) yield return null;
                    if (_turnAbortRequested || !isInCombat) yield break;
                    if (!combatSlot.HasMonster() || combatSlot.CurrentMonster != monsterBefore || IsMonsterDying(monsterBefore))
                    {
                        var tw = combatPlayer;
                        EndCombat(monsterDefeated: true, playerDefeated: false); // lo mató una respuesta: ya no golpea
                        if (tw != null && tw.health <= 0) StartCoroutine(DeathOutsideCombatRoutine(tw));
                        yield break;
                    }
                }
                // Knight: con tiradas de ataque de 1 el atacante también le causa daño de combate
                if (monsterBefore.alsoHitOnRoll > 0 && rollValue == monsterBefore.alsoHitOnRoll)
                {
                    int kDmg = combatPlayer.attackDamage + combatRollAttackBonus;
                    ClearRollAttackBonus();
                    MonsterDamageSourceOverride = combatPlayer;
                    try { MonsterSlotManager.Instance.DamageMonster(combatSlot, kDmg); }
                    finally { MonsterDamageSourceOverride = null; }
                    if (kDmg > 0) OnMonsterCombatHit(monsterBefore, rollValue, combatPlayer);
                    if (kDmg > 0) FireTrigger(TriggerEvent.OnDealCombatDamage, combatPlayer);
                    yield return new WaitForSeconds(0.4f);
                    while ((_pendingDamageReplacements > 0 || _abaddonPending > 0) || Chain.IsRunning || IsCardDecisionOpen) yield return null;
                    if (_turnAbortRequested || !isInCombat) yield break;
                    if (!combatSlot.HasMonster() || combatSlot.CurrentMonster != monsterBefore || IsMonsterDying(monsterBefore))
                    {
                        var killer = combatPlayer;
                        EndCombat(monsterDefeated: true, playerDefeated: false);
                        if (killer != null && killer.health <= 0) StartCoroutine(DeathOutsideCombatRoutine(killer));
                        yield break;
                    }
                }
                if (monsterAtk <= 0)
                {
                    yield return new WaitForSeconds(0.3f);
                }
                else
                {
                    combatSlot.PlayAttackAnimation();
                    yield return new WaitForSeconds(0.3f);
                    int hpBeforeHit = combatPlayer.health;
                    ChangePlayerHealth(combatPlayer, -monsterAtk);
                    int dealtToActive = LastDamageDealt; // con reducciones/prevenciones ya aplicadas (Rage Creep pasa este mismo daño)
                    OnMonsterDealtCombatDamage(monsterBefore); // Greed: cada jugador pierde 4¢
                    while (_pendingDamageReplacements > 0 || _abaddonPending > 0 || Chain.IsRunning) yield return null; // Guppy's Hairball: el daño puede estar esperando una tirada
                    if (combatPlayer.health < hpBeforeHit) { OnMonsterCombatDamageS(monsterBefore, combatSlot); while (_pendingDamageReplacements > 0 || _abaddonPending > 0 || Chain.IsRunning || IsCardDecisionOpen) yield return null; } // Roundy / Monstro II
                    if (combatPlayer.health < hpBeforeHit) OnMonsterHurtPlayerInCombat(monsterBefore, combatPlayer, combatSlot, dealtToActive); // Mega Fatty / Keeper Head / Rage Creep (el daño que de verdad causó, con buffs y reducciones, aunque al activo le quedara menos vida)
                    if (combatPlayer.health < hpBeforeHit && rollValue == 1) { FireHurtOnAttackRoll1(combatPlayer, monsterBefore, null); while (_pendingDamageReplacements > 0 || _abaddonPending > 0 || Chain.IsRunning) yield return null; } // Pink Eye
                }
                if (FlushRedCandleAfterHit()) // Red Candle: después del golpe del monstruo
                {
                    yield return null;
                    while ((_pendingDamageReplacements > 0 || _abaddonPending > 0) || Chain.IsRunning || IsCardDecisionOpen) yield return null;
                }
                if (_turnAbortRequested || !isInCombat) yield break;
                if (combatPlayer.health <= 0)
                {
                    // Penalizaciones de muerte (con selección interactiva)
                    if (CardPreviewUI.Instance != null)
                    {
                        CardPreviewUI.Instance.HidePreview();
                    }
                    yield return StartCoroutine(ApplyDeathPenaltiesRoutine(combatPlayer));
                    EndCombat(monsterDefeated: false, playerDefeated: true);
                    // Tras pagar penalizaciones por muerte, pasar el turno al siguiente jugador
                    EndCurrentTurn();
                    yield break;
                }
            }

            // (El disparador de combate del monstruo ya se resolvió antes del golpe)

            // Verificar muertes post-trigger
            if (combatPlayer.health <= 0)
            {
                if (CardPreviewUI.Instance != null)
                {
                    CardPreviewUI.Instance.HidePreview();
                }
                yield return StartCoroutine(ApplyDeathPenaltiesRoutine(combatPlayer));
                EndCombat(monsterDefeated: false, playerDefeated: true);
                // Tras pagar penalizaciones por muerte, pasar el turno al siguiente jugador
                EndCurrentTurn();
                yield break;
            }
            if (!combatSlot.HasMonster() || (combatSlot.CurrentMonster != monsterBefore || IsMonsterDying(monsterBefore)))
            {
                EndCombat(monsterDefeated: true, playerDefeated: false);
                yield break;
            }

            // Permitir siguiente tirada a solicitud del jugador
            combatIsRolling = false;
            combatAwaitingRoll = true;
            // Pequeña pausa de respiro
            yield return new WaitForSeconds(0.1f);
        }

        // Seguridad: si salimos del bucle, terminar combate si sigue marcado
        if (isInCombat)
        {
            EndCombat(monsterDefeated: false, playerDefeated: false);
        }
    }

    private void EndCombat(bool monsterDefeated, bool playerDefeated)
    {
        var endedPlayer = combatPlayer;
        var endedSlot = combatSlot;
        ClearGusCombatState();
        isInCombat = false;
        combatPlayer = null;
        combatSlot = null;
        combatAwaitingRoll = false;
        combatIsRolling = false;
        combatRollRequested = false;
        ClearRollAttackBonus();
        ResumeTurnTimer();
        Debug.Log($"[GameManager][DIAG] EndCombat: isInCombat=false, monsterDefeated={monsterDefeated}, playerDefeated={playerDefeated}, turnTimerPauseCount={turnTimerPauseCount}");
        OnCombatEnded?.Invoke(endedPlayer, endedSlot);
        // Debug.Log($"[Combat] Termina combate. MonsterDefeated={monsterDefeated}, PlayerDefeated={playerDefeated}");

        // Quitar highlight del monstruo (si sigue existiendo)
        if (endedSlot != null)
        {
            ApplyCombatHighlight(endedSlot, false);
            ClearAllCombatHighlights();
        }

        // Si el monstruo fue derrotado, cerrar cualquier preview abierta
        if (monsterDefeated && CardPreviewUI.Instance != null)
        {
            CardPreviewUI.Instance.HidePreview();
        }
    }

    /// <summary>
    /// Penalizaciones de muerte: -1 moneda (si tiene), descartar 1 Loot de la mano (si tiene),
    /// descartar 1 objeto controlado no eterno (si tiene). Luego reaparece con vida al máximo.
    /// </summary>
    /// <summary>Jugadores muertos que aún no pagaron sus penalizaciones.</summary>
    private readonly List<PlayerData> _deathOrderQueue = new List<PlayerData>();

    /// <summary>¿'p' es el siguiente en pagar? (el más cercano al jugador activo en orden de turno, empezando por él mismo)</summary>
    private bool FirstInDeathOrder(PlayerData p)
    {
        int n = players.Count;
        if (n == 0) return true;
        int Off(PlayerData x) { int i = players.IndexOf(x); return i < 0 ? int.MaxValue : ((i - currentPlayerIndex) % n + n) % n; }
        _deathOrderQueue.RemoveAll(x => x == null);
        int mine = Off(p);
        foreach (var q in _deathOrderQueue) if (q != p && Off(q) < mine) return false;
        return true;
    }

    private System.Collections.IEnumerator ApplyDeathPenaltiesRoutine(PlayerData player)
    {
        if (player == null) yield break;

        // La cadena tiene prioridad: primero se resuelven los efectos que la muerte puso en ella (The Left Hand: el otro jugador
        // elige qué objeto recargar) y recién después el jugador muerto paga sus penalizaciones.
        yield return null;
        float chainWait = 0f;
        while ((Chain.IsRunning || IsCardDecisionOpen) && chainWait < GameClock.NoLimit)
        {
            chainWait += GameClock.DeltaTime;
            yield return null;
        }

        // Ver comentario junto a _deathPenaltyInProgress: esperar a que cualquier otra
        // penalización de muerte en curso termine antes de tocar los campos compartidos.
        // Si mueren varios a la vez: paga primero el jugador activo y luego los demás en orden de turno
        if (!_deathOrderQueue.Contains(player)) _deathOrderQueue.Add(player);
        float orderWait = 0f;
        while (_deathPenaltyInProgress || (orderWait < 3f && !FirstInDeathOrder(player)))
        {
            if (!_deathPenaltyInProgress) orderWait += GameClock.DeltaTime; // red de seguridad: alguien en la cola que nunca llega a pagar
            yield return null;
        }
        _deathOrderQueue.Remove(player);
        _deathPenaltyInProgress = true;
        OnDeathPenaltyStatus?.Invoke(player, true); // los demás ven "X está pagando sus penalidades"
        ShowDeathPenaltyStatusLocal(player, true);
        yield return StartCoroutine(ApplyDeathPenaltiesRoutineLocked(player));
        // Al morir, todos los objetos activos del jugador se descargan hasta el inicio de su turno
        // También los de "recarga al final del turno": no se recargan al final del turno en que morió el dueño (ver ProcessEndTurnEffects),
        // sino al final de su SIGUIENTE turno.
        bool anyTapped = false;
        foreach (var it in player.activeItems)
        {
            if (it == null || it.isPassive || it.cardType == CardType.Soul || !it.isReady || it.itemActivationType == ItemActivationType.PaidActive) continue; // los de paga nunca se descargan
            it.isReady = false;
            anyTapped = true;
            OnItemStateChanged?.Invoke(player, it);
        }
        if (anyTapped) { RefreshBoardItems(player); OnItemsChanged?.Invoke(player); }
        // Disparado DESPUÉS de pagar todas las penalizaciones (moneda, loot, objeto) pero
        // ANTES de liberar el lock — para objetos como Lazarus' Rags ("cada vez que mueras,
        // después de pagar las penalizaciones, gana +1 tesoro").
        bool deathTriggerFired = ProcessDeathPenaltyPaidTriggers(player);
        OnDeathPenaltyPaid?.Invoke(player);
        // Dejar que el aviso del trigger (p.ej. Lazarus' Rags) se vea unos segundos antes de que el
        // turno pase al siguiente (StartPlayerTurn oculta la preview).
        if (deathTriggerFired) yield return new WaitForSeconds(3f);
        OnDeathPenaltyStatus?.Invoke(player, false);
        ShowDeathPenaltyStatusLocal(player, false);
        _deathPenaltyInProgress = false;
    }

    /// <summary>
    /// Ejecuta directo (sin pasar por EffectStackManager) los triggers pasivos de "al morir"
    /// del jugador. Los bloques equivalentes de "Inicio"/"Fin" de turno en ProcessStartTurnEffects/
    /// ProcessEndTurnEffects empujan al stack en vez de ejecutar directo — pero StackEntry.Push
    /// solo se resuelve cuando autoResolveIfIdle=true (con ventana de respuesta) o cuando algo
    /// llama PassPriority() lo suficiente, y ninguno de los dos pasa acá (no hay UI que interactúe
    /// con la pila para un trigger automático como este), así que el efecto quedaba empujado en
    /// la pila para siempre sin ejecutarse nunca. Para un trigger sin objetivo ni necesidad de
    /// respuesta de otros jugadores, ejecutar directo es más simple y confiable.
    /// </summary>
    private bool ProcessDeathPenaltyPaidTriggers(PlayerData player)
    {
        if (player == null) return false;
        bool fired = false;
        var allPassive = new List<CardData>(player.passiveItems);
        foreach (var passive in allPassive)
        {
            if (passive == null || passive.passiveModifiers == null) continue;
            foreach (var mod in passive.passiveModifiers)
            {
                if (mod == null) continue;
                if (mod.modifierType == PassiveModifierType.EventTrigger && mod.triggerDescription.Contains("Muerte"))
                {
                    Debug.Log($"[GameManager][DIAG] ProcessDeathPenaltyPaidTriggers: {player.playerName} tiene '{passive.cardName}' con trigger de muerte, triggerEffect={(mod.triggerEffect == null ? "NULL" : mod.triggerEffect.name)}");
                    mod.triggerEffect?.Execute(player, passive, this, null);
                    OnPassiveItemTriggered?.Invoke(player, passive);
                    fired = true;
                }
            }
        }
        return fired;
    }

    private System.Collections.IEnumerator ApplyDeathPenaltiesRoutineLocked(PlayerData player)
    {
        yield return StartCoroutine(ShadowOfWarRoutine(player)); // Shadow of War: antes de la pena, destruye un objeto no eterno

        // Debug.Log($"[Death] Aplicando penalizaciones a {player.playerName}");

        // Orden de las penalizaciones: 1) carta de Loot, 2) objeto (tesoro), 3) moneda (con animación).

        var shadow = ShadowOwnerFor(player); // Shadow: otro jugador elige el objeto y se queda el Loot y las ¢ que este pierda

        // 1) Descartar 1 carta de Loot de la mano (selección del jugador si es posible)
        CardData lootToDiscard = null;
        var lootOptions = new System.Collections.Generic.List<CardData>();
        bool soulbondSpared = SoulbondSpares(player); // Soulbond: no descarta Loot ni pierde ¢
        if (soulbondSpared) LogGame($"{LogName(player)} no descarta Loot ni pierde ¢ por su muerte ({LogCardName("Soulbond")})");
        for (int i = 0; i < player.hand.Count && !soulbondSpared; i++)
        {
            var c = player.hand[i];
            if (c != null && c.cardType == CardType.Loot)
                lootOptions.Add(c);
        }
        if (lootOptions.Count == 1)
        {
            // Auto-descartar si hay exactamente una carta
            var autoLoot = lootOptions[0];
            // Posición de la mano ANTES de descartar (DiscardCard suprime visuals de Loot; sin
            // una animación que las reanude, la pila quedaba congelada hasta que el watchdog de
            // 2.5s la liberaba a la fuerza — por eso nunca se veía ninguna animación acá).
            Vector3? autoLootStartPos = TryGetPlayerHandWorldPosition(player);
            int autoLootHandIndex = player.hand.IndexOf(autoLoot);
            if (shadow != null) { yield return StartCoroutine(ShadowTakeLootRoutine(shadow, player, autoLoot)); goto ShadowLootDone; }
            DiscardCard(player, autoLoot);
            OnDeathPenaltyLootDiscarded?.Invoke(player, autoLoot, autoLootHandIndex);
            // Si el jugador que murió es el jugador LOCAL de este proceso, PlayerHandUI.
            // HandleCardDiscarded ya reacciona al OnCardDiscarded de arriba y anima esta misma
            // carta desde su mano real (AnimateCardToDiscard) — y esa rutina ya se encarga de
            // ResumeDiscardVisuals al llegar. Lanzar ACÁ otra vuelo (AnimateItemToDiscard, desde
            // el abanico world-space del tablero) duplicaba la animación: la carta parecía salir
            // a la vez de la mano y del abanico. Solo hace falta este vuelo extra para el caso en
            // que nadie más la vaya a animar (observadores / el propio jugador si es remoto, ya
            // que ApplyDeathPenaltiesRoutine corre solo en el servidor).
            if (!IsLocalPlayer(player))
            {
                if (autoLootStartPos.HasValue)
                {
                    AnimateItemToDiscard(autoLoot, player, autoLootStartPos.Value);
                }
                else
                {
                    ResumeDiscardVisuals(autoLoot.cardType, refreshNow: true);
                }
            }
        }
        else if (lootOptions.Count > 1)
        {
            bool selectionCompleted = false;
            BeginLootDiscardSelection(player, (selected) =>
            {
                lootToDiscard = selected;
                selectionCompleted = true;
            });
            // Esperar a que el jugador escoja una carta de Loot de su mano, con timeout de 30s
            float lootTimeout = GameClock.NoLimit;
            float lootElapsed = 0f;
            while (!selectionCompleted && awaitingLootDiscardSelection && lootElapsed < lootTimeout)
            {
                lootElapsed += GameClock.DeltaTime;
                yield return null;
            }
            // Si se agotó el tiempo, elegir una carta al azar
            if (!selectionCompleted && awaitingLootDiscardSelection)
            {
                lootToDiscard = lootOptions[UnityEngine.Random.Range(0, lootOptions.Count)];
                // Debug.Log($"[Death] Timeout 30s en selección de Loot. Se descarta al azar: {lootToDiscard.cardName}");
                OnLootDiscardSelectionTimedOut?.Invoke(player);
            }

            if (lootToDiscard == null)
            {
                // Fallback: última carta de Loot si no se pudo seleccionar
                lootToDiscard = lootOptions[lootOptions.Count - 1];
            }
            if (lootToDiscard != null && shadow != null && player.hand.Contains(lootToDiscard))
            {
                yield return StartCoroutine(ShadowTakeLootRoutine(shadow, player, lootToDiscard));
            }
            else if (lootToDiscard != null)
            {
                Vector3? lootStartPos = TryGetPlayerHandWorldPosition(player);
                int lootHandIndex = player.hand.IndexOf(lootToDiscard);
                DiscardCard(player, lootToDiscard);
                OnDeathPenaltyLootDiscarded?.Invoke(player, lootToDiscard, lootHandIndex);
                // Mismo motivo que en la rama de auto-descarte de arriba: si el jugador es el
                // local de este proceso, PlayerHandUI ya anima esta carta sola (y ya reanuda las
                // visuals) — no duplicar el vuelo acá.
                if (!IsLocalPlayer(player))
                {
                    if (lootStartPos.HasValue)
                    {
                        AnimateItemToDiscard(lootToDiscard, player, lootStartPos.Value);
                    }
                    else
                    {
                        ResumeDiscardVisuals(lootToDiscard.cardType, refreshNow: true);
                    }
                }
            }
            // Si llegamos acá por timeout (nunca se llamó a ConfirmLootDiscardSelection, que es
            // el único otro lugar que resetea esto), awaitingLootDiscardSelection se quedaba en
            // true para siempre — bloqueando EndCurrentTurn indefinidamente a partir de ahora.
            awaitingLootDiscardSelection = false;
            lootSelectionPlayer = null;
            onLootDiscardSelected = null;
            pendingLootSelectionCandidate = null;
            // Asegurar overlay desactivado tras finalizar selección o fallback
            SetSelectionOverlay(false);
            if (turnAnnouncerUI != null)
            {
                turnAnnouncerUI.HideMessage();
            }
        }

        ShadowLootDone: ;
        // 3) Descartar 1 objeto controlado no eterno (activo o pasivo) - selección interactiva
        // Construir lista de opciones válidas (excluyendo almas y eternos)
        var validItems = new System.Collections.Generic.List<CardData>();
        foreach (var c in player.activeItems)
        {
            if (c != null && !c.isEternal && !c.hiddenCurse && c.cardType != CardType.Soul) validItems.Add(c);
        }
        foreach (var c in player.passiveItems)
        {
            if (c != null && !c.isEternal && !c.hiddenCurse && c.cardType != CardType.Soul) validItems.Add(c);
        }
        if (shadow != null && validItems.Count > 1)
        {
            // Shadow: lo elige su dueño; luego se destruye como si fuera el único elegible
            CardData shadowPick = null;
            yield return StartCoroutine(ShadowPickItemRoutine(shadow, player, validItems, c => shadowPick = c));
            validItems = new System.Collections.Generic.List<CardData> { shadowPick };
        }
        if (validItems.Count == 1 && TryChestInstead(player, validItems[0]))
        {
            // The Chest: en vez de destruirse se convierte en un alma
        }
        else if (validItems.Count == 1)
        {
            // Auto-descartar si hay exactamente un objeto válido
            var item = validItems[0];
            
            // ANTES de quitar el item, obtener su posición en el tablero
            Vector3 itemWorldPos = Vector3.zero;
            if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var board) && board != null)
            {
                itemWorldPos = GetItemWorldPositionBeforeRemoval(board, item);
            }
            
            // Quitar de activos o pasivos
            if (!player.activeItems.Remove(item))
                player.passiveItems.Remove(item);
            
            // Refrescar el board para que el item desaparezca del tablero
            if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out board) && board != null)
            {
                board.ForceRefreshItems();
            }
            
            // Battle Royale: si este jugador fue atacado este turno, el objeto va al jugador activo en vez de al descarte
            if (!TryGiveDeathItemToAttacker(player, item))
            {
                // Suprimir visual del descarte hasta que termine la animación
                SuppressDiscardVisuals(ItemDiscardType(item));

                var pile = GetDiscardPile(ItemDiscardType(item));
                pile.Add(item);
                OnCardDiscarded?.Invoke(player, item);
                OnDeathPenaltyItemDiscarded?.Invoke(player, item, itemWorldPos);
                // Debug.Log($"[Death] {player.playerName} descarta objeto (auto): {item.cardName}");

                // Animar el item volando al descarte (con la posición guardada)
                AnimateItemToDiscard(item, player, itemWorldPos);
            }
        }
        else if (validItems.Count > 1)
        {
            CardData itemToDiscard = null;
            bool itemSelectionCompleted = false;
            BeginItemDiscardSelection(player, (selected) =>
            {
                itemToDiscard = selected;
                itemSelectionCompleted = true;
            });
            // Esperar a que el jugador confirme un objeto no eterno a descartar, con timeout de 30s
            float itemTimeout = GameClock.NoLimit;
            float itemElapsed = 0f;
            while (!itemSelectionCompleted && awaitingItemDiscardSelection && itemElapsed < itemTimeout)
            {
                itemElapsed += GameClock.DeltaTime;
                yield return null;
            }
            // Si se agotó el tiempo, elegir un objeto al azar
            if (!itemSelectionCompleted && awaitingItemDiscardSelection)
            {
                itemToDiscard = validItems[UnityEngine.Random.Range(0, validItems.Count)];
                // Quitar de su lista para simular confirmación
                if (!player.activeItems.Remove(itemToDiscard))
                    player.passiveItems.Remove(itemToDiscard);
                // Debug.Log($"[Death] Timeout 30s en selección de item. Se descarta al azar: {itemToDiscard.cardName}");
                OnItemDiscardSelectionTimedOut?.Invoke(player);
            }

            if (itemToDiscard == null)
            {
                // Fallback: último elegible (prioriza activos)
                for (int i = player.activeItems.Count - 1; i >= 0 && itemToDiscard == null; i--)
                {
                    var c = player.activeItems[i];
                    if (c != null && !c.isEternal && !c.hiddenCurse && c.cardType != CardType.Soul)
                    {
                        itemToDiscard = c;
                        player.activeItems.RemoveAt(i);
                    }
                }
                for (int i = player.passiveItems.Count - 1; i >= 0 && itemToDiscard == null; i--)
                {
                    var c = player.passiveItems[i];
                    if (c != null && !c.isEternal && !c.hiddenCurse && c.cardType != CardType.Soul)
                    {
                        itemToDiscard = c;
                        player.passiveItems.RemoveAt(i);
                    }
                }
            }

            if (itemToDiscard != null && TryChestInstead(player, itemToDiscard)) itemToDiscard = null; // The Chest: se vuelve alma
            if (itemToDiscard != null)
            {
                // ANTES de quitar el item, obtener su posición en el tablero
                Vector3 itemWorldPos = Vector3.zero;
                if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var board2) && board2 != null)
                {
                    itemWorldPos = GetItemWorldPositionBeforeRemoval(board2, itemToDiscard);
                }
                
                // Si no se eliminó en fallback, quitar de su lista
                if (player.activeItems.Contains(itemToDiscard)) player.activeItems.Remove(itemToDiscard);
                else if (player.passiveItems.Contains(itemToDiscard)) player.passiveItems.Remove(itemToDiscard);

                // Refrescar el board para que el item desaparezca del tablero
                if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var board) && board != null)
                {
                    board.ForceRefreshItems();
                }

                // Battle Royale: si este jugador fue atacado este turno, el objeto va al jugador activo en vez de al descarte
                if (!TryGiveDeathItemToAttacker(player, itemToDiscard))
                {
                    // Suprimir visual del descarte hasta que termine la animación
                    SuppressDiscardVisuals(ItemDiscardType(itemToDiscard));

                    // Enviar al descarte correspondiente
                    var pile = GetDiscardPile(ItemDiscardType(itemToDiscard));
                    pile.Add(itemToDiscard);
                    OnCardDiscarded?.Invoke(player, itemToDiscard);
                    OnDeathPenaltyItemDiscarded?.Invoke(player, itemToDiscard, itemWorldPos);
                    // Debug.Log($"[Death] {player.playerName} descarta objeto: {itemToDiscard.cardName}");

                    // Animar el item volando al descarte (con la posición guardada)
                    AnimateItemToDiscard(itemToDiscard, player, itemWorldPos);
                }
            }
            // Mismo motivo que en la sección de Loot: por timeout nunca se llama a
            // ConfirmItemDiscardSelection (el único otro lugar que resetea esto), así que sin
            // este reseteo explícito awaitingItemDiscardSelection se quedaba en true para
            // siempre, bloqueando EndCurrentTurn indefinidamente.
            awaitingItemDiscardSelection = false;
            itemSelectionPlayer = null;
            onItemDiscardSelected = null;
            // Asegurar overlay desactivado tras finalizar selección o fallback
            SetSelectionOverlay(false);
            SetItemDiscardHighlight(player, false);
            if (turnAnnouncerUI != null)
            {
                turnAnnouncerUI.HideMessage();
            }
        }

        // 3) Perder 1 moneda si tiene: al final, con la animación de la moneda yendo del jugador al
        // mazo de Loot (pequeña espera para que no se pise con el vuelo de la carta/objeto anterior).
        if (soulbondSpared) { }
        else if (player.coins > 0 && shadow != null)
        {
            yield return new WaitForSeconds(0.6f);
            TransferCoins(player, shadow, 1); // Shadow: la moneda que pierde va a su dueño
        }
        else if (player.coins > 0)
        {
            yield return new WaitForSeconds(0.6f);
            Vector2? lootPileScreen = TryGetDiscardPileScreenCenter(CardType.Loot);
            ChangePlayerCoins(player, -1);
            if (CoinGainAnimator.Instance != null) CoinGainAnimator.Instance.PlayCoinLoss(player, 1, lootPileScreen);
            // Los demás jugadores ven la misma animación en su pantalla
            OnCoinLossAnimation?.Invoke(player, 1);
        }

        // Maldiciones: tras pagar las penalizaciones se destruyen
        DestroyAllCursesOf(player);

        // Flip (The Enigma): después de pagar las penalizaciones, voltea el personaje, lo recarga, descarta la mano y lootea 3
        yield return StartCoroutine(FlipAfterDeathRoutine(player));

        // NO curar acá: la regla oficial es que un jugador se queda a 0 de vida (muerto/
        // incapacitado) hasta que se cure junto con todos al FINAL de un turno cualquiera
        // (ProcessEndTurnEffects, ya implementado). Antes esta rutina lo revivía de inmediato
        // apenas terminaba de pagar la penalización, lo cual contradecía esa regla.
    }

    /// <summary>
    /// Devuelve los ataques restantes del jugador en este turno.
    /// </summary>
    // Ataques extra que solo pueden gastarse contra el mazo de monstruos (Big Spider). Siempre <= ataques restantes.
    private readonly System.Collections.Generic.Dictionary<int, int> deckOnlyAttacks = new System.Collections.Generic.Dictionary<int, int>();
    private bool _combatIsDeckAttack;

    public int DeckOnlyAttacks(PlayerData p)
    {
        if (p == null || !deckOnlyAttacks.TryGetValue(p.playerId, out int n)) return 0;
        return Mathf.Clamp(n, 0, GetRemainingAttacks(p));
    }

    /// <summary>Ataques que pueden usarse contra un monstruo de un espacio o contra un jugador (sin los exclusivos del mazo).</summary>
    public int GetRemainingFreeAttacks(PlayerData p) => Mathf.Max(0, GetRemainingAttacks(p) - DeckOnlyAttacks(p));

    private void ConsumeAttack(PlayerData p, bool deckAttack)
    {
        int deckOnly = DeckOnlyAttacks(p);
        if (deckAttack && deckOnly > 0) deckOnlyAttacks[p.playerId] = deckOnly - 1; // el mazo gasta primero los exclusivos
        remainingAttacksByPlayer[p.playerId] = Mathf.Max(0, GetRemainingAttacks(p) - 1);
        // Ataques obligatorios: el mazo cumple primero los "al mazo"; cualquier ataque cumple los "una vez adicional"
        if (deckAttack && p.mustAttackDeck > 0) { p.mustAttackDeck--; OnPlayerLootStateChanged?.Invoke(p); }
        else if (p.mustAttackAny > 0) { p.mustAttackAny--; OnPlayerLootStateChanged?.Invoke(p); }
        OnAttackDeclaredForRooms(p); // Blood Lust (habitación) / Blessing of the Inner Eye
        RefreshExtraAttackBadge(p);
    }

    /// <summary>Espada dorada: cuántos ataques adicionales OPCIONALES le quedan (los obligatorios ya tienen su propio indicador).</summary>
    internal void RefreshExtraAttackBadge(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        int must = p.mustAttackAny + p.mustAttackDeck;
        int v = Mathf.Clamp(GetRemainingAttacks(p) - must, 0, 15); // ataques que PUEDE hacer (el normal incluido); 15 = "cualquier cantidad de veces" (Bum-Bo!)
        if (v == p.extraAttacksBadge) return;
        p.extraAttacksBadge = v;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    public int GetRemainingAttacks(PlayerData player)
    {
        if (player == null) return 0;
        if (!remainingAttacksByPlayer.TryGetValue(player.playerId, out int remaining))
            return 0;
        return Mathf.Max(0, remaining);
    }

    /// <summary>
    /// Concede ataques adicionales (p.ej. por carta o efecto de monstruo).
    /// </summary>
    public void GrantExtraAttack(PlayerData player, int count = 1, bool deckOnly = false, bool mandatory = false)
    {
        if (player == null || count <= 0) return;
        int current = GetRemainingAttacks(player);
        remainingAttacksByPlayer[player.playerId] = current + count;
        if (deckOnly) deckOnlyAttacks[player.playerId] = DeckOnlyAttacks(player) + count;
        if (mandatory)
        {
            // Ambush / Conquest: "debe atacar": no puede terminar el turno hasta usar estos ataques
            if (deckOnly) player.mustAttackDeck += count; else player.mustAttackAny += count;
            OnPlayerLootStateChanged?.Invoke(player);
        }
        else player.optionalExtraAttacks += count; // "puede atacar una vez adicional": espada dorada
        RefreshExtraAttackBadge(player);
        // Debug.Log($"[Combat] {player.playerName} gana {count} ataque(s) adicional(es). Restantes: {remainingAttacksByPlayer[player.playerId]}");
    }

    /// <summary>
    /// Solicita la siguiente tirada en el combate actual (p.ej. doble clic al monstruo en combate).
    /// </summary>
    public void RequestCombatRollNext(MonsterSlot slot)
    {
        if (!isInCombat || slot == null || slot != combatSlot) return;
        if (!combatAwaitingRoll || combatIsRolling) return;
        combatRollRequested = true;
    }

    /// <summary>
    /// Consulta si un slot es el monstruo actualmente en combate.
    /// </summary>
    public bool IsInCombatSlot(MonsterSlot slot)
    {
        return isInCombat && combatSlot == slot;
    }

    /// <summary>
    /// Obtiene el slot del monstruo en combate (si existe).
    /// </summary>
    public MonsterSlot GetCombatSlot()
    {
        return combatSlot;
    }

    /// <summary>
    /// Quita el tinte azul de "en combate" de TODOS los monstruos (inmediato, sin tween). El resaltado
    /// de un combate solo se apagaba en el servidor y sobre el objeto del slot en ese momento: si el
    /// monstruo cambiaba de objeto o un tween de daño pisaba el de restauración, o el proceso era un
    /// cliente (que nunca lo apagaba), la carta se quedaba azul para siempre.
    /// </summary>
    private void ClearAllCombatHighlights()
    {
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return;
        foreach (var slot in slots)
        {
            if (slot == null) continue;
            var obj = slot.GetMonsterObject();
            if (obj == null) continue;
            foreach (var sr in obj.GetComponentsInChildren<SpriteRenderer>(true))
            {
                sr.DOKill();
                sr.color = new Color(1f, 1f, 1f, sr.color.a);
            }
        }
    }

    // ---- Marca de combate: icono de "vena de enfado" encima del monstruo que se está atacando (todas
    // las pantallas, vía OnCombatStarted/OnCombatEnded; se quita al terminar el combate). Reemplaza al
    // tinte azul, que solo se aplicaba en el servidor. ----
    private GameObject _combatMarker;
    private Sprite _angerSprite;

    private void ShowCombatMarker(PlayerData attacker, MonsterSlot slot)
    {
        HideCombatMarker();
        if (slot == null) return;
        var obj = slot.GetMonsterObject();
        if (obj == null) return;
        var sr = obj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = obj.GetComponentInChildren<SpriteRenderer>();
        if (sr == null) return;
        _combatMarker = BuildAngerMarker(sr, obj.transform);
    }

    /// <summary>Crea el icono pulsante de "vena de enfado" en la esquina superior derecha de 'sr', como hijo de 'parent'.</summary>
    private GameObject BuildAngerMarker(SpriteRenderer sr, Transform parent)
    {
        if (sr == null || parent == null) return null;
        if (_angerSprite == null) _angerSprite = Resources.Load<Sprite>("Elementos/AngerVein");
        if (_angerSprite == null) return null;

        var go = new GameObject("CombatAngerMarker");
        go.transform.SetParent(parent, true);
        var msr = go.AddComponent<SpriteRenderer>();
        msr.sprite = _angerSprite;
        msr.sortingLayerID = sr.sortingLayerID;
        msr.sortingOrder = sr.sortingOrder + 30;

        // Esquina superior derecha de la carta, ~38% de su ancho (medidas de mundo)
        var b = sr.bounds;
        float spriteW = Mathf.Max(0.0001f, _angerSprite.bounds.size.x);
        float worldScale = (b.size.x * 0.38f) / spriteW;
        go.transform.position = new Vector3(b.max.x - b.size.x * 0.1f, b.max.y - b.size.y * 0.06f, sr.transform.position.z - 0.2f);
        float parentScale = Mathf.Max(0.0001f, Mathf.Abs(parent.lossyScale.x));
        go.transform.localScale = Vector3.one * (worldScale / parentScale);
        go.transform.DOScale(go.transform.localScale * 1.18f, 0.5f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetLink(go);
        return go;
    }

    private void HideCombatMarker()
    {
        if (_combatMarker == null) return;
        _combatMarker.transform.DOKill();
        Destroy(_combatMarker);
        _combatMarker = null;
    }

    // Visual helpers
    private void ApplyCombatHighlight(MonsterSlot slot, bool on)
    {
        if (slot == null) return;
        var obj = slot.GetMonsterObject();
        if (obj == null) return;
        var sr = obj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = obj.GetComponentInChildren<SpriteRenderer>();
        if (sr == null) return;
        if (on)
        {
            var tint = new Color(0.8f, 0.9f, 1f, sr.color.a);
            sr.DOKill();
            sr.DOColor(tint, 0.15f).SetEase(Ease.OutQuad);
        }
        else
        {
            // Best-effort to approximate original by removing bluish tint
            var restore = new Color(1f, 1f, 1f, sr.color.a);
            sr.DOKill();
            sr.DOColor(restore, 0.15f).SetEase(Ease.OutQuad);
        }
    }

    private void SetSelectionOverlay(bool on)
    {
        // Preferir el overlay del DiceRoller para unificar estilo (fondo oscuro con fade)
        if (diceRollerUI != null)
        {
            diceRollerUI.SetOverlay(on);
            return;
        }

        // Fallback: usar una Image asignada desde el inspector
        if (selectionDimOverlay != null)
        {
            selectionDimOverlay.gameObject.SetActive(on);
        }
    }

    /// <summary>
    /// Exponer la capa de animación para otros componentes de UI (p.ej. animaciones de monedas).
    /// </summary>
    public RectTransform GetAnimationLayerRect()
    {
        return animationLayer;
    }

    #endregion

    #region Death Penalty Selection Hooks

    /// <summary>
    /// Inicia el modo de selección de descarte de Loot: el jugador debe hacer clic en una carta de Loot en su mano.
    /// </summary>
    private void BeginLootDiscardSelection(PlayerData player, System.Action<CardData> onSelected, int count = 1, int promptKind = 0)
    {
        _lootPromptKind = promptKind;
        _lootDiscardNeeded = Mathf.Max(1, count);
        _lootDiscardPicked.Clear();
        awaitingLootDiscardSelection = true;
        onLootDiscardSelected = onSelected;
        lootSelectionPlayer = player;
        pendingLootSelectionCandidate = null;
        // Debug.Log("[Death] Elige una carta de Loot de tu mano para descartar.");
        // Este método corre siempre en el servidor (ApplyDeathPenaltiesRoutine es parte de la
        // simulación real). Si el jugador que tiene que elegir NO es el jugador local de esta
        // pantalla, el mensaje/overlay NO debe mostrarse acá — antes se mostraba siempre,
        // así que si moría un jugador remoto, el mensaje de "descarta una carta" aparecía en
        // la pantalla del host aunque fuera OTRO jugador quien tenía que elegir (y nunca podía
        // hacerlo, porque su propia pantalla no sabía que tenía que hacerlo).
        if (IsLocalPlayer(player))
        {
            if (turnAnnouncerUI != null)
            {
                turnAnnouncerUI.ShowPersistentMessage(LootPromptText(_lootDiscardNeeded));
            }
            SetSelectionOverlay(true);
        }
        OnLootDiscardSelectionBegan?.Invoke(player);
    }

    /// <summary>
    /// Inicia el modo de selección de descarte de OBJETO no eterno (activos o pasivos).
    /// </summary>
    private void BeginItemDiscardSelection(PlayerData player, System.Action<CardData> onSelected)
    {
        awaitingItemDiscardSelection = true;
        onItemDiscardSelected = onSelected;
        itemSelectionPlayer = player;
        // Debug.Log("[Death] Elige un objeto NO eterno para descartar.");
        // Mismo motivo que en BeginLootDiscardSelection: no mostrar la UI local si quien tiene
        // que elegir no es el jugador de esta pantalla.
        if (IsLocalPlayer(player))
        {
            if (turnAnnouncerUI != null)
            {
                turnAnnouncerUI.ShowPersistentMessage("Descarta un objeto no eterno");
            }
            SetSelectionOverlay(true);
            SetItemDiscardHighlight(player, true);
        }
        OnItemDiscardSelectionBegan?.Invoke(player);
    }

    /// <summary>
    /// Resalta (o apaga el resaltado de) los objetos de un jugador en SU PROPIA pantalla, para
    /// que quede claro que está en modo "elegir qué descartar" — antes no había ninguna señal
    /// visual, a diferencia de apuntar con una bomba (que sí resalta los objetivos válidos).
    /// </summary>
    private void SetItemDiscardHighlight(PlayerData player, bool on)
    {
        if (player == null) return;
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var board) && board != null)
        {
            board.SetItemsHighlighted(on);
        }
    }

    /// <summary>
    /// Llamado por la UI de la mano cuando se hace clic en una carta. Si estamos en selección de descarte y la carta es Loot, la toma.
    /// </summary>
    public void NotifyHandCardClicked(CardData clicked)
    {
        if (!awaitingLootDiscardSelection || clicked == null) return;
        if (clicked.cardType != CardType.Loot) return; // Solo aceptamos Loot para esta selección
        if (lootSelectionPlayer == null) return;
        // Asegurar que la carta pertenece a la mano del jugador relevante
        if (!lootSelectionPlayer.hand.Contains(clicked)) return;

        // No confirmar inmediatamente: solo marcar la candidata para que el botón de la preview pueda confirmar
        pendingLootSelectionCandidate = clicked;
        // Debug.Log($"[Death] Candidata seleccionada (pendiente de confirmar): {clicked.cardName}");
    }

    /// <summary>
    /// Notificación de click sobre un objeto activo/pasivo durante selección de descarte de item.
    /// Nota: La UI correspondiente debe llamar a GameManager.ConfirmItemDiscardSelection(card) desde su botón de confirmar
    /// y abrir un preview que muestre el botón "Descartar"; este método sirve de placeholder por si más adelante
    /// se integran clics directos sobre paneles de items.
    /// </summary>
    public void NotifyItemClicked(CardData clicked)
    {
        // Si en el futuro tenemos UI clicable para items, podríamos marcar una candidata aquí.
        // Por ahora no hacemos nada para evitar confirmar sin preview.
        if (!awaitingItemDiscardSelection || clicked == null) return;
        if (itemSelectionPlayer == null) return;
        if (clicked.isEternal || clicked.hiddenCurse || clicked.cardType == CardType.Soul) return;
        // La confirmación se hará en ConfirmItemDiscardSelection.
    }

    /// <summary>
    /// Confirma el descarte de la carta seleccionada durante el modo de selección de Loot.
    /// </summary>
    public void ConfirmLootDiscardSelection(CardData card)
    {
        if (!awaitingLootDiscardSelection || card == null) return;
        if (lootSelectionPlayer == null) return;
        if (card.cardType != CardType.Loot) return;
        if (!lootSelectionPlayer.hand.Contains(card)) return;
        if (_lootDiscardPicked.Contains(card)) return;

        if (_lootDiscardNeeded > 1)
        {
            // Descarte en bloque: marcar la carta y esperar a las demás; el callback recibe cada una al elegirla
            _lootDiscardPicked.Add(card);
            _lootDiscardNeeded--;
            pendingLootSelectionCandidate = null;
            onLootDiscardSelected?.Invoke(card);
            if (IsLocalPlayer(lootSelectionPlayer) && turnAnnouncerUI != null)
                turnAnnouncerUI.ShowPersistentMessage(LootPromptText(_lootDiscardNeeded, true));
            return;
        }

        var cb = onLootDiscardSelected;
        onLootDiscardSelected = null;
        awaitingLootDiscardSelection = false;
        pendingLootSelectionCandidate = null;
        var owner = lootSelectionPlayer;
        lootSelectionPlayer = null;
        _lootDiscardNeeded = 1;
        cb?.Invoke(card);
        // Debug.Log($"[Death] Confirmado descarte: {card.cardName}");
        // Desactivar overlay de enfoque
        SetSelectionOverlay(false);
        if (turnAnnouncerUI != null)
        {
            turnAnnouncerUI.HideMessage();
        }
    }

    /// <summary>
    /// Confirma el descarte del objeto seleccionado (no eterno) durante la selección de penalización por muerte.
    /// Debe llamarse desde el botón "Descartar" del preview correspondiente a un item (cuando exista esa UI).
    /// </summary>
    public void ConfirmItemDiscardSelection(CardData item)
    {
        if (!awaitingItemDiscardSelection || item == null) return;
        if (itemSelectionPlayer == null) return;
        if (item.isEternal || item.hiddenCurse || item.cardType == CardType.Soul) return;
        // Verificar que el item pertenezca al jugador (activo o pasivo)
        bool owned = itemSelectionPlayer.activeItems.Contains(item) || itemSelectionPlayer.passiveItems.Contains(item);
        if (!owned) return;

        var cb = onItemDiscardSelected;
        onItemDiscardSelected = null;
        awaitingItemDiscardSelection = false;
        var owner = itemSelectionPlayer;
        itemSelectionPlayer = null;
        cb?.Invoke(item);
        // Debug.Log($"[Death] Confirmado descarte de objeto: {item.cardName}");
        SetSelectionOverlay(false);
        SetItemDiscardHighlight(owner, false);
        if (turnAnnouncerUI != null)
        {
            turnAnnouncerUI.HideMessage();
        }
    }

    public bool IsAwaitingItemDiscardSelection() => awaitingItemDiscardSelection;
    public bool IsValidItemDiscardCandidate(CardData item)
    {
        if (!awaitingItemDiscardSelection || itemSelectionPlayer == null || item == null) return false;
        if (item.isEternal || item.hiddenCurse || item.cardType == CardType.Soul) return false;
        return itemSelectionPlayer.activeItems.Contains(item) || itemSelectionPlayer.passiveItems.Contains(item);
    }

    public bool IsAwaitingLootDiscardSelection() => awaitingLootDiscardSelection;
    public PlayerData GetLootSelectionPlayer() => lootSelectionPlayer;
    public PlayerData GetItemSelectionPlayer() => itemSelectionPlayer;
    public bool IsValidLootDiscardCandidate(CardData card)
    {
        return awaitingLootDiscardSelection && lootSelectionPlayer != null && card != null && card.cardType == CardType.Loot && lootSelectionPlayer.hand.Contains(card) && !_lootDiscardPicked.Contains(card);
    }

    /// <summary>
    /// Reproduce en un cliente remoto la misma UI que BeginLootDiscardSelection habría
    /// mostrado localmente si el jugador que muere fuera el host — sin esto, el mensaje +
    /// overlay de "descarta una carta" aparecía en la pantalla del servidor/host aunque quien
    /// realmente estuviera muriendo (y tuviera que elegir) fuera OTRO jugador.
    /// </summary>
    internal void ApplyRemoteLootDiscardSelectionPending(PlayerData player, int count = 1, int promptKind = 0)
    {
        if (player == null) return;
        _lootPromptKind = promptKind;
        _lootDiscardNeeded = Mathf.Max(1, count);
        _lootDiscardPicked.Clear();
        awaitingLootDiscardSelection = true;
        lootSelectionPlayer = player;
        pendingLootSelectionCandidate = null;
        if (turnAnnouncerUI != null) turnAnnouncerUI.ShowPersistentMessage(LootPromptText(_lootDiscardNeeded));
        SetSelectionOverlay(true);
    }

    /// <summary>Cliente remoto: mandó una carta de un descarte en bloque; sigue eligiendo hasta completar.</summary>
    internal void RemoteLootPickSubmitted(CardData card)
    {
        if (card != null && !_lootDiscardPicked.Contains(card)) _lootDiscardPicked.Add(card);
        _lootDiscardNeeded--;
        if (_lootDiscardNeeded <= 0) { ClearLocalLootDiscardSelectionUIOnly(); return; }
        if (turnAnnouncerUI != null) turnAnnouncerUI.ShowPersistentMessage(LootPromptText(_lootDiscardNeeded, true));
    }

    /// <summary>
    /// Limpia el estado local de selección de Loot SIN confirmar nada (la confirmación real la
    /// resuelve el servidor vía NetworkGameBridge.SubmitLootDiscardSelectionServerRpc) — usado
    /// en el cliente remoto justo después de mandar su elección.
    /// </summary>
    internal void ClearLocalLootDiscardSelectionUIOnly()
    {
        _lootDiscardNeeded = 1;
        _lootDiscardPicked.Clear();
        awaitingLootDiscardSelection = false;
        lootSelectionPlayer = null;
        pendingLootSelectionCandidate = null;
        onLootDiscardSelected = null;
        SetSelectionOverlay(false);
        if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage();
    }

    /// <summary>Igual que ApplyRemoteLootDiscardSelectionPending, pero para objetos.</summary>
    internal void ApplyRemoteItemDiscardSelectionPending(PlayerData player)
    {
        if (player == null) return;
        awaitingItemDiscardSelection = true;
        itemSelectionPlayer = player;
        if (turnAnnouncerUI != null) turnAnnouncerUI.ShowPersistentMessage("Descarta un objeto no eterno");
        SetSelectionOverlay(true);
        SetItemDiscardHighlight(player, true);
    }

    /// <summary>Igual que ClearLocalLootDiscardSelectionUIOnly, pero para objetos.</summary>
    internal void ClearLocalItemDiscardSelectionUIOnly()
    {
        var owner = itemSelectionPlayer;
        awaitingItemDiscardSelection = false;
        itemSelectionPlayer = null;
        onItemDiscardSelected = null;
        SetSelectionOverlay(false);
        SetItemDiscardHighlight(owner, false);
        if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage();
    }

    #endregion

    #endregion
}
