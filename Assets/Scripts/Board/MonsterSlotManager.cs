using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

/// <summary>
/// Gestiona los slots de monstruos en el tablero.
/// Llena los slots al inicio y cuando un monstruo es derrotado.
/// </summary>
public class MonsterSlotManager : MonoBehaviour
{
    public static MonsterSlotManager Instance { get; private set; }

    [Header("Monster Slots")]
    [Tooltip("Slots donde aparecen los monstruos en el tablero")]
    [SerializeField] private List<MonsterSlot> monsterSlots = new List<MonsterSlot>();
    
    [Header("Dynamic Slots Configuration")]
    [Tooltip("Prefab del MonsterSlot para crear slots dinámicamente")]
    [SerializeField] private GameObject monsterSlotPrefab;
    
    [Tooltip("Contenedor donde se instancian los nuevos slots")]
    [SerializeField] private Transform slotsContainer;
    
    [Tooltip("Número inicial de slots al comenzar la partida")]
    [SerializeField] private int initialSlotCount = 2;
    
    [Tooltip("Número máximo de slots permitidos")]
    [SerializeField] private int maxSlotCount = 4;

    [Header("Prefab Configuration")]
    [Tooltip("Prefab de carta de monstruo para instanciar en los slots")]
    [SerializeField] private GameObject monsterCardPrefab;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        maxSlotCount = Mathf.Max(maxSlotCount, HardMaxSlots); // sin el tope de 4: se agregan espacios y la fila se achica
        // (las posiciones originales se guardan recién al crear el primer espacio extra, ya con el tablero acomodado)
    }

    /// <summary>Máximo de espacios de monstruo (antes 4 por la escena; ahora se crean más y la fila se reacomoda).</summary>
    public const int HardMaxSlots = 10;
    private readonly BoardRowLayout _layout = new BoardRowLayout();

    private void CaptureLayout()
    {
        var ts = new List<Transform>();
        foreach (var s in monsterSlots) if (s != null) ts.Add(s.transform);
        _layout.Capture(ts);
    }

    /// <summary>Reparte los espacios de monstruo en el ancho original de la fila (más de los de la escena = cartas más chicas).</summary>
    public void LayoutSlots(bool animate = true)
    {
        CaptureLayout();
        var ts = new List<Transform>();
        foreach (var s in monsterSlots) if (s != null) ts.Add(s.transform);
        _layout.Apply(ts, animate);
    }

    private bool _attackSubscribed;

    private void TrySubscribeAttack()
    {
        if (_attackSubscribed || GameManager.Instance == null) return;
        GameManager.Instance.OnMonsterAttackChanged += HandleMonsterAttackChanged;
        GameManager.Instance.OnRoomChanged += HandleRoomChangedRefreshAttack;
        GameManager.Instance.OnDamageShieldChanged += HandleDamageShieldChanged;
        _attackSubscribed = true;
    }

    private void OnEnable()
    {
        if (GameManager.Instance != null)
        {
            TrySubscribeAttack();
        }
    }

    private void OnDisable()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnMonsterAttackChanged -= HandleMonsterAttackChanged;
            GameManager.Instance.OnRoomChanged -= HandleRoomChangedRefreshAttack;
            GameManager.Instance.OnDamageShieldChanged -= HandleDamageShieldChanged;
            _attackSubscribed = false;
        }
    }

    /// <summary>Yum Heart: el corazón de vida del monstruo se ve azul mientras tiene el escudo.</summary>
    private void HandleDamageShieldChanged(PlayerData p, CardData monster, bool on)
    {
        if (monster == null) return;
        foreach (var slot in monsterSlots)
        {
            if (slot != null && slot.HasMonster() && slot.GetMonsterData() == monster)
            {
                slot.SetDamageShieldVisual(on);
                break;
            }
        }
    }

    /// <summary>
    /// Refresca el número de ataque mostrado en el slot cuya carta recibió un buff temporal
    /// (p.ej. Blood Lust) — sin esto, el attackDamage cambia en los datos pero el texto del
    /// slot se queda con el valor viejo hasta el próximo refresh por otra razón.
    /// </summary>
    private void HandleMonsterAttackChanged(CardData monsterCard) => RefreshAttackDisplay(monsterCard);

    /// <summary>Habitación nueva (Black Champions: +1 de ataque): refresca el ataque de todos los espacios.</summary>
    private void HandleRoomChangedRefreshAttack(CardData oldRoom, CardData newRoom, bool initial)
    {
        SyncRoomSlot(newRoom);
        foreach (var slot in GetAllSlots()) if (slot != null && slot.HasMonster()) slot.UpdateAttackDisplay();
    }

    // ---------------------------------------------------------------- Habitación que puede ser atacada (Gus)

    private MonsterSlot _roomSlot;
    public MonsterSlot RoomSlot => _roomSlot;
    public static bool IsAttackableRoom(CardData room) => room != null && room.roomPassive == RoomPassive.Gus;

    /// <summary>Corre en todos los procesos al cambiar la habitación: si es atacable, aparece como monstruo encima del mazo de habitaciones.</summary>
    private void SyncRoomSlot(CardData newRoom)
    {
        bool want = IsAttackableRoom(newRoom);
        if (_roomSlot != null && (!want || _roomSlot.GetMonsterData() == null || _roomSlot.GetMonsterData().cardId != newRoom.cardId))
        {
            _roomSlot.ClearMonster();
            Destroy(_roomSlot.gameObject);
            _roomSlot = null;
        }
        if (!want || _roomSlot != null || monsterSlotPrefab == null) return;
        var deck = GameObject.Find("MazoSalas");
        var template = monsterSlots.Count > 0 ? monsterSlots[0] : null;
        var obj = Instantiate(monsterSlotPrefab, slotsContainer != null ? slotsContainer : transform);
        obj.name = "RoomMonsterSlot";
        if (template != null) { obj.transform.rotation = template.transform.rotation; obj.transform.localScale = template.transform.localScale; }
        if (deck != null) obj.transform.position = new Vector3(deck.transform.position.x, deck.transform.position.y, template != null ? template.transform.position.z : deck.transform.position.z);
        _roomSlot = obj.GetComponent<MonsterSlot>();
        if (_roomSlot == null) { Destroy(obj); return; }
        _roomSlot.IsRoomSlot = true;
        if (newRoom.sourceScriptableObject != null) newRoom.health = newRoom.sourceScriptableObject.health; // entra con la vida completa
        var card = CreateMonsterCardObject(newRoom);
        MoveStatsBelowCard(card); // la carta es horizontal: las estadísticas van debajo, no encima del arte
        if (card != null) _roomSlot.SetMonster(newRoom, card);
    }

    /// <summary>Gus: baja la fila de estadísticas (vida/dado/ataque) para que quede justo debajo de la carta.</summary>
    private static void MoveStatsBelowCard(GameObject cardObj)
    {
        if (cardObj == null) return;
        var main = cardObj.GetComponent<SpriteRenderer>();
        if (main == null) main = cardObj.GetComponentInChildren<SpriteRenderer>();
        Transform stats = null;
        foreach (var t in cardObj.GetComponentsInChildren<Transform>(true)) if (t != null && t.name == "StatsContainer") { stats = t; break; }
        if (main == null || main.sprite == null || stats == null) return;
        bool any = false;
        var sb = new Bounds();
        foreach (var r in stats.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (r == null || r == main || r.sprite == null) continue;
            if (!any) { sb = r.bounds; any = true; } else sb.Encapsulate(r.bounds);
        }
        if (!any) return;
        var cb = main.bounds;
        float dy = (cb.min.y - cb.size.y * 0.04f) - sb.max.y;
        if (dy < 0f) stats.position += new Vector3(0f, dy, 0f);
    }

    /// <summary>Refresca el número de ataque del slot que contiene esta carta (llamable directo, sin depender del evento).</summary>
    public void RefreshAttackDisplay(CardData monsterCard)
    {
        if (monsterCard == null) return;
        bool found = false;
        foreach (var slot in GetAllSlots())
        {
            if (slot != null && slot.HasMonster() && slot.GetMonsterData() == monsterCard)
            {
                slot.UpdateAttackDisplay();
                found = true;
                break;
            }
        }
        if (!found) Debug.LogWarning($"[MonsterSlotManager][DIAG] No hay slot con la carta '{monsterCard.cardName}' para refrescar su ataque ({monsterCard.attackDamage})");
    }

    /// <summary>
    /// Crea un GameObject de carta de monstruo configurado para el CardData dado (sin asignarlo a ningún slot).
    /// </summary>
    /// <summary>Eventos y maldiciones no tienen vida/dado/ataque: se oculta la fila de estadísticas de la carta.</summary>
    private static void ApplyStatsVisibility(GameObject cardObj, CardData card)
    {
        if (cardObj == null || card == null) return;
        bool show = card.monsterKind == MonsterKind.Normal;
        foreach (var t in cardObj.GetComponentsInChildren<Transform>(true))
            if (t != null && t.name == "StatsContainer") t.gameObject.SetActive(show);
    }

    public GameObject CreateMonsterCardObject(CardData monsterCard)
    {
        if (monsterCardPrefab == null)
        {
            Debug.LogError("[MonsterSlotManager] No hay prefab de carta de monstruo asignado");
            return null;
        }
        GameObject cardObj = Instantiate(monsterCardPrefab);
        ApplyStatsVisibility(cardObj, monsterCard);
        CardUI cardUI = cardObj.GetComponent<CardUI>();
        if (cardUI != null)
        {
            Sprite frontSprite = monsterCard.frontSprite;
            if (frontSprite == null && !string.IsNullOrEmpty(monsterCard.frontSpritePath))
            {
                frontSprite = Resources.Load<Sprite>(monsterCard.frontSpritePath);
            }
            cardUI.SetCardData(monsterCard, frontSprite, null);
        }
        return cardObj;
    }

    /// <summary>
    /// Coloca un monstruo como overlay encima del slot indicado.
    /// </summary>
    public void PlaceOverlayMonster(MonsterSlot slot, CardData monsterCard)
    {
        if (slot == null || monsterCard == null || slot.IsRoomSlot) return; // Gus: no se le pone nada encima
        var obj = CreateMonsterCardObject(monsterCard);
        if (obj == null) return;
        slot.SetMonsterOverlay(monsterCard, obj);
        // Avisa a NetworkGameBridge (si está en red) que este slot cambió de contenido, para
        // que los demás clientes se enteren de inmediato en vez de esperar a un mirror de
        // combate que puede tardar (o directamente no llegar si nadie ataca ese monstruo).
        GameManager.Instance?.NotifyMonsterSlotContentChanged(slot);
    }

    private void Start()
    {
        TrySubscribeAttack(); // por si GameManager aún no existía en OnEnable (el ataque mostrado no se refrescaba tras un buff)
        // Crear slots iniciales si no hay slots en la lista
        if (monsterSlots.Count == 0 && monsterSlotPrefab != null && slotsContainer != null)
        {
            CreateInitialSlots();
        }
        // Ya no llenamos automáticamente aquí; el GameManager llamará a FillInitialSlots
        // una vez que la configuración del juego haya terminado (después de la selección de personajes).
    }

    /// <summary>
    /// Llena todos los slots vacíos con monstruos del mazo
    /// </summary>
    public void FillInitialSlots()
    {
        // Debug.Log($"[MonsterSlotManager] Llenando {initialSlotCount} slots iniciales de monstruos");
        
        int slotsToFill = Mathf.Min(initialSlotCount, monsterSlots.Count);
        if (GameManager.Instance != null) GameManager.Instance.RevealingInitialSlots = true;
        try {
        
        for (int i = 0; i < slotsToFill; i++)
        {
            if (monsterSlots[i] != null && !monsterSlots[i].HasMonster())
            {
                DrawMonsterToSlot(monsterSlots[i]);
            }
        }
        } finally { if (GameManager.Instance != null) { GameManager.Instance.RevealingInitialSlots = false; GameManager.Instance.ReturnHeldSpecialMonsters(); } }
    }

    /// <summary>
    /// Roba un monstruo del mazo y lo coloca en el slot especificado
    /// </summary>
    public void DrawMonsterToSlot(MonsterSlot slot)
    {
        if (slot == null)
        {
            Debug.LogWarning("[MonsterSlotManager] Slot es null");
            return;
        }
        if (slot.IsRoomSlot) return; // el espacio de la habitación nunca se repone del mazo de monstruos

        if (GameManager.Instance == null)
        {
            Debug.LogError("[MonsterSlotManager] No hay GameManager");
            return;
        }

        // Robar carta de monstruo del mazo
        // Fuera del llenado inicial un evento/maldición se coloca en el espacio, hace su efecto y se va; el espacio se vuelve a reponer
        var gmi = GameManager.Instance;
        bool rawReveal = !gmi.RevealingInitialSlots && !NetworkPrototypeHelper.IsRemoteClient && gmi.GetCurrentPlayer() != null;
        CardData monsterCard = rawReveal ? gmi.DrawRawMonster() : gmi.RevealMonsterCard();
        
        if (monsterCard == null)
        {
            Debug.LogWarning("[MonsterSlotManager] No hay más monstruos en el mazo");
            return;
        }

        // Debug.Log($"[MonsterSlotManager] Carta robada: {monsterCard.cardName} - HP:{monsterCard.health}, Dice:{monsterCard.diceRequirement}, ATK:{monsterCard.attackDamage}, Rewards: {monsterCard.rewardLootCards} Loot, {monsterCard.rewardCoins}¢");

        // Crear instancia visual de la carta
        if (monsterCardPrefab != null)
        {
            GameObject cardObj = Instantiate(monsterCardPrefab, slot.transform);
        ApplyStatsVisibility(cardObj, monsterCard);
            
            // Configurar la carta visual
            CardUI cardUI = cardObj.GetComponent<CardUI>();
            if (cardUI != null)
            {
                Sprite frontSprite = monsterCard.frontSprite;
                if (frontSprite == null && !string.IsNullOrEmpty(monsterCard.frontSpritePath))
                {
                    frontSprite = Resources.Load<Sprite>(monsterCard.frontSpritePath);
                }
                
                cardUI.SetCardData(monsterCard, frontSprite, null);
            }

            // Configurar el slot
            slot.SetMonster(monsterCard, cardObj);
            if (rawReveal) gmi.NotifyMonsterSlotContentChanged(slot); // los demás jugadores ven el monstruo nuevo del espacio
            if (rawReveal && monsterCard.monsterKind != MonsterKind.Normal)
            {
                gmi.ResolvePlacedSpecial(slot, monsterCard, gmi.GetCurrentPlayer(), false, false);
            }
        }
        else
        {
            Debug.LogError("[MonsterSlotManager] No hay prefab de carta de monstruo asignado");
        }
    }

    /// <summary>
    /// Prototipo de red: coloca directamente una carta de monstruo ya conocida (resuelta
    /// por el cliente desde un cardId recibido del servidor) en un slot, sin robar del
    /// mazo local (que en el cliente no tiene por qué coincidir con el del servidor tras
    /// el setup inicial). Si el slot ya muestra esa misma carta, no hace nada (evita
    /// destruir/reconstruir visualmente slots que no cambiaron).
    /// </summary>
    public void SetMonsterDirect(MonsterSlot slot, CardData monsterCard)
    {
        if (slot == null || monsterCard == null || slot.IsRoomSlot) return;
        if (slot.HasMonster() && slot.GetMonsterData().cardId == monsterCard.cardId) return;

        slot.ClearMonster();

        if (monsterCardPrefab == null)
        {
            Debug.LogError("[MonsterSlotManager] No hay prefab de carta de monstruo asignado");
            return;
        }

        GameObject cardObj = Instantiate(monsterCardPrefab, slot.transform);
        ApplyStatsVisibility(cardObj, monsterCard);
        CardUI cardUI = cardObj.GetComponent<CardUI>();
        if (cardUI != null)
        {
            Sprite frontSprite = monsterCard.frontSprite;
            if (frontSprite == null && !string.IsNullOrEmpty(monsterCard.frontSpritePath))
            {
                frontSprite = Resources.Load<Sprite>(monsterCard.frontSpritePath);
            }
            cardUI.SetCardData(monsterCard, frontSprite, null);
        }
        slot.SetMonster(monsterCard, cardObj);
    }

    /// <summary>
    /// Derrota un monstruo (lo remueve del slot y rellena con uno nuevo)
    /// </summary>
    public void DefeatMonster(MonsterSlot slot, PlayerData playerWhoDefeated = null)
    {
        if (slot == null || !slot.HasMonster()) return;

        CardData defeatedMonster = slot.GetMonsterData();
        if (GameManager.Instance != null && GameManager.Instance.IsMonsterDying(defeatedMonster)) return; // ya murió: espera su efecto
        if (GameManager.Instance != null && GameManager.Instance.TryPreventMonsterDeath(slot, defeatedMonster)) return; // Headless Horseman
        if (slot.IsRoomSlot) { GameManager.Instance?.DefeatRoomMonster(slot, playerWhoDefeated); return; } // Gus
        bool wasOverlay = false;
        bool deferRefill = false;
        // Determinar si el derrotado es un overlay comparando con el campo interno (si expuesto)
        // Como no tenemos acceso directo, inferimos: si el slot tiene monstruo base y además overlay, CurrentMonster será overlay.
        // Añadimos método HasOverlay para comprobarlo.
        try { wasOverlay = slot.HasOverlay(); } catch { wasOverlay = false; }
        // Debug.Log($"[MonsterSlotManager] Monstruo '{defeatedMonster.cardName}' derrotado");

        // Determinar jugador que recibe la recompensa
        PlayerData rewardPlayer = playerWhoDefeated;
        if (rewardPlayer == null && GameManager.Instance != null)
        {
            rewardPlayer = GameManager.Instance.GetCurrentPlayer();
        }

        // Calcular recompensas (usar exactamente lo configurado, sin defaults)
        int coins = defeatedMonster.rewardCoins;
        int lootCards = defeatedMonster.rewardLootCards;
        int treasures = defeatedMonster.rewardTreasure;
    int soulsMin = defeatedMonster.rewardSoulsMin;
    int soulsMax = defeatedMonster.rewardSoulsMax;
    // Recompensa fija de almas: usar el mayor de ambos campos (permite dejar uno en 0)
    int soulsFixed = Mathf.Max(soulsMin, soulsMax);
    if (GameManager.Instance != null && GameManager.Instance.SoulGainBlocked) soulsFixed = 0; // All Hallows' Eve: no se gana el alma (el monstruo va al descarte)
    // Habitación activa (Blessing of the Sack): las recompensas de monedas, Loot y tesoros se duplican
    int rewardMult = GameManager.Instance != null ? GameManager.Instance.GetMonsterRewardMultiplier() : 1;
    if (GameManager.Instance != null) rewardMult *= GameManager.Instance.DeathRewardMultiplier(defeatedMonster); // Dinga: x2 con un 6
    if (rewardMult > 1) { coins *= rewardMult; lootCards *= rewardMult; treasures *= rewardMult; }

        // Debug.Log($"[MonsterSlotManager] Derrotado '{defeatedMonster.cardName}' - Recompensas: {coins}¢, {lootCards} Loot, {treasures} Treasure, {soulsMin}-{soulsMax} Souls");

        // Otorgar recompensas
        if (rewardPlayer != null && GameManager.Instance != null)
        {
            // Monedas base
            if (coins > 0)
            {
                GameManager.Instance.ChangePlayerCoinsFromMonster(rewardPlayer, coins, slot);
                // Debug.Log($"[MonsterSlotManager] Otorgadas {coins} monedas a {rewardPlayer.playerName}");
            }

            // Loot fijo: se reparte de una en una (cada carta vuela del mazo a la mano), no todas en una sola animación
            if (lootCards > 0) GameManager.Instance.GiveLootCards(rewardPlayer, lootCards);

            // Tesoros
            // Los tesoros van SIEMPRE al tablero del jugador (nunca a la mano), con la misma animación que al comprarlos
            if (treasures > 0) GameManager.Instance.GrantTreasuresStaggered(rewardPlayer, treasures);

            // Almas (rango)
            // Rag Man: el alma se gana recién después de su tirada (con 1 o 6 vuelve al mazo y no se gana)
            bool soulsDeferred = GameManager.Instance.DefersSoulReward(defeatedMonster);
            if (soulsFixed > 0 && !soulsDeferred)
            {
                // Debug.Log($"[MonsterSlotManager] Otorgando {soulsFixed} almas a {rewardPlayer.playerName} por derrotar '{defeatedMonster.cardName}'");
                GameManager.Instance.AddSouls(rewardPlayer, soulsFixed, defeatedMonster);
            }
            else
            {
                // Debug.Log($"[MonsterSlotManager] '{defeatedMonster.cardName}' no otorga almas (soulsFixed={soulsFixed})");
            }
        }

        // Si el monstruo NO otorga almas, va al descarte
        bool givesNoSouls = (soulsFixed <= 0);
        // Con efecto "al morir" (y sin alma que se lleve la carta ya): se queda en su espacio hasta resolverlo
        bool holdDying = GameManager.Instance != null
            && GameManager.Instance.ShouldHoldDyingMonster(defeatedMonster, soulsFixed > 0 && !GameManager.Instance.DefersSoulReward(defeatedMonster));
        if (holdDying)
        {
            GameManager.Instance.HoldDyingMonster(slot, defeatedMonster, givesNoSouls);
            GameManager.Instance.NotifyMonsterSlotContentChanged(slot);
            GameManager.Instance.FireMonsterDeathEffects(defeatedMonster, rewardPlayer);
            GameManager.Instance.OnAnyMonsterDied(defeatedMonster); // Stoney
            GameManager.Instance.OnMonsterKilled(rewardPlayer);
            return;
        }
        if (givesNoSouls && GameManager.Instance != null && defeatedMonster.deathReturnDepth > 0)
        {
            GameManager.Instance.ReturnDeadMonsterToDeck(defeatedMonster); // Delirium: a N cartas de la cima del mazo
        }
        else if (givesNoSouls && GameManager.Instance != null)
        {
            GameManager.Instance.DiscardMonster(defeatedMonster, slot.transform.position);
            // Debug.Log($"[MonsterSlotManager] '{defeatedMonster.cardName}' enviado al descarte de monstruos");
        }

        if (wasOverlay)
        {
            // Si era un overlay, eliminar solo el top y mantener el monstruo base en el slot
            slot.RemoveTopMonsterOnly();
            if (!slot.HasMonster()) deferRefill = true; // estaba encima de un espacio vacío: al quedar libre se repone
        }
        else
        {
            // Si era el monstruo base, limpiar y reponer como siempre
            slot.ClearMonster();
            deferRefill = true; // el espacio se repone cuando terminen todas las recompensas y efectos del monstruo muerto
        }

        // Cualquiera de las dos ramas de arriba cambia lo que este slot muestra. Antes solo se
        // avisaba a los demás clientes si esto pasaba DENTRO de un combate activo (vía el
        // mirror de "combate terminado") — un monstruo derrotado por una bomba u otro efecto de
        // carta (que no pasa por BeginCombat/EndCombat en absoluto) nunca se sincronizaba, y el
        // slot quedaba mostrando contenido distinto en cada pantalla indefinidamente.
        GameManager.Instance?.NotifyMonsterSlotContentChanged(slot);

        // Efectos "cuando esto muera" (Boom Fly, Big Spider...): entran en la cadena
        GameManager.Instance?.FireMonsterDeathEffects(defeatedMonster, rewardPlayer);
        GameManager.Instance?.OnAnyMonsterDied(defeatedMonster); // Stoney: cuando otro monstruo muera, esto muere

        // Habitaciones: a quien recibe la recompensa se le pregunta si quiere pasar de habitación
        GameManager.Instance?.OnMonsterKilled(rewardPlayer);

        if (deferRefill)
        {
            if (GameManager.Instance != null && !NetworkPrototypeHelper.IsRemoteClient)
                GameManager.Instance.RunWhenChainIdle(() =>
                {
                    if (slot == null || slot.HasMonster()) return;
                    DrawMonsterToSlot(slot);
                    GameManager.Instance.NotifyMonsterSlotContentChanged(slot);
                });
            else DrawMonsterToSlot(slot);
        }
    }

    /// <summary>
    /// Aplica daño a un monstruo específico
    /// </summary>
    public void DamageMonster(MonsterSlot slot, int damage)
    {
        if (slot == null || !slot.HasMonster()) return;

        CardData monster = slot.GetMonsterData();
        if (GameManager.Instance != null && GameManager.Instance.IsMonsterDying(monster)) return; // muerto esperando su efecto
        // The Duke of Flies: "cada vez que esto fuera a recibir daño, el jugador activo tira- 1: previene ese daño" (el daño espera la tirada)
        if (GameManager.Instance != null && GameManager.Instance.TryBeginMonsterPreventRoll(slot, monster, damage)) return;
        // Yum Heart: previene la próxima instancia de daño a este monstruo
        if (GameManager.Instance != null && GameManager.Instance.ConsumeMonsterDamageShield(monster)) return;
        // The Hierophant: previene la próxima instancia de hasta N de daño (el escudo se gasta aunque prevenga menos)
        if (monster.damageInstanceCap > 0 && damage > 0)
        {
            damage -= Mathf.Min(damage, monster.damageInstanceCap);
            monster.damageInstanceCap = 0;
            if (damage <= 0) return;
        }
        // Mom's Bra: la próxima instancia de daño se reduce a 1
        if (monster.damageReduceTo1 && damage > 0) { damage = 1; monster.damageReduceTo1 = false; }
        monster.health = Mathf.Max(0, monster.health - damage); // nunca menos de 0 aunque el daño sobre
        // Dark One: +N de ataque hasta el final del turno cada vez que recibe daño
        if (damage > 0 && GameManager.Instance != null) GameManager.Instance.LogMonsterDamaged(monster, damage); // chat: daño y vida restante
        if (damage > 0 && monster.health == 1 && monster.rollAtOneHealth && GameManager.Instance != null) GameManager.Instance.FireGlobinAtOne(monster); // Globin
        if (damage > 0 && GameManager.Instance != null) GameManager.Instance.OnMonsterTookDamage(monster, damage);

        // Debug.Log($"[MonsterSlotManager] {monster.cardName} recibe {damage} de daño. Vida restante: {monster.health}");

        // Actualizar UI del slot
        slot.UpdateHealthDisplay();
        
            // Si murió, derrotarlo (sin animación para evitar errores de DOTween)
        if (monster.health <= 0)
        {
            DefeatMonster(slot, GameManager.Instance != null ? GameManager.Instance.GetCurrentPlayer() : null);
        }
            else if (damage > 0)
            {
                // Solo reproducir animación si el monstruo sobrevive
                slot.PlayTakeDamageAnimation();
            }
    }

    /// <summary>
    /// Cura a un monstruo específico (no puede exceder su vida inicial)
    /// </summary>
    public void HealMonster(MonsterSlot slot, int healAmount)
    {
        if (slot == null || !slot.HasMonster()) return;

        CardData monster = slot.GetMonsterData();
        
        // Obtener la vida máxima del ScriptableObject original
        int maxHealth = monster.health; // Vida actual
        if (monster.sourceScriptableObject != null)
        {
            maxHealth = GameManager.MonsterMaxHealth(monster); // vida impresa (+1 con Red Champions)
        }

        int oldHealth = monster.health;
        // Clampear ANTES de sumar, no después: si healAmount es muy grande (p.ej. se pasa
        // int.MaxValue a propósito para "curar completo" sin calcular el faltante),
        // oldHealth + healAmount desborda el int y da un número basura (incluso negativo)
        // en vez de quedar limitado a maxHealth.
        int cappedHeal = Mathf.Max(0, Mathf.Min(healAmount, maxHealth - oldHealth));
        monster.health = oldHealth + cappedHeal;
        int actualHeal = monster.health - oldHealth;

        // Debug.Log($"[MonsterSlotManager] {monster.cardName} se cura {actualHeal} HP. Vida: {monster.health}/{maxHealth}");

        // Actualizar UI del slot
        slot.UpdateHealthDisplay();
    }

    /// <summary>
    /// Obtiene todos los slots de monstruos
    /// </summary>
    public List<MonsterSlot> GetAllSlots()
    {
        var list = new List<MonsterSlot>(monsterSlots);
        if (_roomSlot != null) list.Add(_roomSlot); // Gus: siempre al final (mismo índice en servidor y clientes)
        return list;
    }

    /// <summary>
    /// Obtiene todos los monstruos activos
    /// </summary>
    public List<CardData> GetActiveMonsters()
    {
        List<CardData> monsters = new List<CardData>();
        foreach (var slot in GetAllSlots())
        {
            if (slot.HasMonster())
            {
                monsters.Add(slot.GetMonsterData());
            }
        }
        return monsters;
    }

    /// <summary>
    /// Procesa un resultado de dado durante el combate contra un monstruo y aplica triggers si corresponde.
    /// (Hook opcional hasta tener un sistema de combate completo)
    /// </summary>
    public void ProcessCombatRoll(MonsterSlot slot, PlayerData attacker, int rollValue)
    {
        if (slot == null || !slot.HasMonster() || GameManager.Instance == null) return;

        CardData monster = slot.GetMonsterData();
        if (monster.hasCombatTrigger && monster.combatTriggerRollValue == rollValue)
        {
            // Animación de trigger del monstruo
            slot.PlayTriggerAnimation();

            // Daño al atacante
            int dmg = Mathf.Max(0, monster.combatTriggerAttackerDamage);
            if (dmg > 0 && attacker != null)
            {
                GameManager.Instance.DamagePlayer(attacker, dmg);
                // Debug.Log($"[MonsterSlotManager] Trigger de combate: tirada {rollValue}. {attacker.playerName} recibe {dmg} de daño");
            }

            // Curación del monstruo
            int heal = Mathf.Max(0, monster.combatTriggerMonsterHeal);
            if (heal > 0)
            {
                HealMonster(slot, heal);
                slot.PlayHealAnimation();
                // Debug.Log($"[MonsterSlotManager] Trigger de combate: tirada {rollValue}. {monster.cardName} se cura {heal} HP");
            }
        }
    }
    
    #region Dynamic Slot Management
    
    /// <summary>
    /// Crea los slots iniciales al comenzar la partida
    /// </summary>
    private void CreateInitialSlots()
    {
        // Debug.Log($"[MonsterSlotManager] Creando {initialSlotCount} slots iniciales");
        
        for (int i = 0; i < initialSlotCount; i++)
        {
            AddMonsterSlot();
        }
    }
    
    /// <summary>
    /// Añade un nuevo slot de monstruo (usado por cartas/efectos)
    /// </summary>
    // Espacios ACTIVOS: el tablero ya trae los espacios hasta el máximo, pero solo los primeros están en uso; expandir activa el siguiente
    private int _activeSlotCount = -1;
    /// <summary>Espacios en uso (los demás del tablero están vacíos esperando una expansión).</summary>
    public int ActiveSlotCount => _activeSlotCount < 0 ? Mathf.Min(initialSlotCount, monsterSlots.Count) : _activeSlotCount;

    /// <summary>Cargar partida: activa (o crea) espacios hasta tener 'count' en uso, sin robar monstruos.</summary>
    public void SetActiveSlotCount(int count)
    {
        int guard = 0;
        while (ActiveSlotCount < count && guard++ < 16) if (!AddMonsterSlot(false)) break;
    }

    public bool AddMonsterSlot(bool fillWithMonster = true)
    {
        if (_activeSlotCount < 0) _activeSlotCount = Mathf.Min(initialSlotCount, monsterSlots.Count);
        if (monsterSlots.Count > _activeSlotCount && _activeSlotCount < maxSlotCount)
        {
            var existing = monsterSlots[_activeSlotCount];
            _activeSlotCount++;
            if (existing != null && !existing.HasMonster() && fillWithMonster) DrawMonsterToSlot(existing);
            return true;
        }
        if (monsterSlots.Count >= maxSlotCount)
        {
            Debug.LogWarning($"[MonsterSlotManager] No se pueden añadir más slots. Máximo: {maxSlotCount}");
            return false;
        }
        
        if (monsterSlotPrefab == null)
        {
            Debug.LogError("[MonsterSlotManager] No hay prefab de MonsterSlot asignado");
            return false;
        }
        
        if (slotsContainer == null)
        {
            Debug.LogWarning("[MonsterSlotManager] No hay contenedor de slots. Usando este transform");
            slotsContainer = transform;
        }
        
        // Instanciar nuevo slot
        CaptureLayout();
        GameObject slotObj = Instantiate(monsterSlotPrefab, slotsContainer);
        MonsterSlot newSlot = slotObj.GetComponent<MonsterSlot>();
        
        if (newSlot != null)
        {
            // Sale desde donde está el último espacio, con su misma rotación/escala, y la fila se reacomoda (más chica)
            var lastSlot = monsterSlots.Count > 0 ? monsterSlots[monsterSlots.Count - 1] : null;
            if (lastSlot != null)
            {
                slotObj.transform.rotation = lastSlot.transform.rotation;
                slotObj.transform.position = lastSlot.transform.position;
                slotObj.transform.localScale = lastSlot.transform.localScale;
            }
            else slotObj.transform.localScale = _layout.TemplateScale;
            monsterSlots.Add(newSlot);
            _activeSlotCount = monsterSlots.Count;
            LayoutSlots(animate: true);
            DG.Tweening.DOTween.Complete(slotObj.transform); // el nuevo ya queda en su lugar final (la carta se reparte hacia ahí)
            // Debug.Log($"[MonsterSlotManager] Nuevo slot añadido. Total: {monsterSlots.Count}/{maxSlotCount}");
            
            // Llenar el nuevo slot con un monstruo (los clientes lo reciben del servidor)
            if (fillWithMonster) DrawMonsterToSlot(newSlot);
            
            return true;
        }
        else
        {
            Debug.LogError("[MonsterSlotManager] El prefab no tiene componente MonsterSlot");
            Destroy(slotObj);
            return false;
        }
    }
    
    /// <summary>
    /// Remueve un slot de monstruo (usado por efectos)
    /// </summary>
    public bool RemoveMonsterSlot(MonsterSlot slot)
    {
        if (slot == null || !monsterSlots.Contains(slot))
        {
            Debug.LogWarning("[MonsterSlotManager] Slot no encontrado o es null");
            return false;
        }
        
        // Limpiar el slot antes de removerlo
        slot.ClearMonster();
        
        // Remover de la lista
        monsterSlots.Remove(slot);
        
        // Destruir el GameObject
        Destroy(slot.gameObject);
        
        // Debug.Log($"[MonsterSlotManager] Slot removido. Total: {monsterSlots.Count}");
        return true;
    }
    
    /// <summary>
    /// Obtiene el número actual de slots
    /// </summary>
    /// <summary>¿El espacio 'i' está en juego? (los de más allá de los activos son espacios de reserva para "expandir")</summary>
    public bool IsSlotActive(int i)
    {
        int active = _activeSlotCount < 0 ? Mathf.Min(initialSlotCount, monsterSlots.Count) : _activeSlotCount;
        return i >= 0 && i < active && i < monsterSlots.Count && monsterSlots[i] != null;
    }

    public int GetSlotCount()
    {
        return monsterSlots.Count;
    }
    
    /// <summary>
    /// Verifica si se puede añadir más slots
    /// </summary>
    public bool CanAddMoreSlots()
    {
        return monsterSlots.Count < maxSlotCount;
    }
    
    #endregion
}
