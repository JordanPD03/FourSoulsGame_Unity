using DG.Tweening;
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

    // ---------------------------------------------------------------- Objeto que puede ser atacado (Anima Sola → The Revenant)

    private readonly List<MonsterSlot> _itemSlots = new List<MonsterSlot>();
    private readonly Dictionary<CardData, CardData> _itemMonsters = new Dictionary<CardData, CardData>();

    /// <summary>Monstruo del otro lado de 'item' (se crea una vez y se reutiliza: mismo CardData mientras dure la partida).</summary>
    public CardData ItemMonsterFor(CardData item)
    {
        if (item == null || item.flipSideMonster == null) return null;
        if (!_itemMonsters.TryGetValue(item, out var m) || m == null) { m = item.flipSideMonster.ToCardData(); _itemMonsters[item] = m; }
        return m;
    }

    /// <summary>
    /// Corre cada frame en TODOS los procesos: cada objeto dado vuelta (flipped) con un monstruo del otro lado tiene su espacio atacable
    /// encima de la carta en el tablero de su dueño; los que volvieron a su lado pierden el espacio. Orden estable: por asiento del dueño.
    /// </summary>
    public void SyncItemSlots(List<PlayerData> players)
    {
        if (players == null) return;
        // Quitar los que ya no corresponden: la carta del monstruo se da vuelta y vuelve a verse el objeto
        for (int i = _itemSlots.Count - 1; i >= 0; i--)
        {
            var s = _itemSlots[i];
            bool keep = s != null && s.ItemCard != null && s.ItemCard.flipped && s.ItemOwner != null
                && (s.ItemOwner.activeItems.Contains(s.ItemCard) || s.ItemOwner.passiveItems.Contains(s.ItemCard));
            if (keep) continue;
            _itemSlots.RemoveAt(i); // fuera de GetAllSlots desde ya (mismos índices en todos los procesos)
            if (s != null) StartCoroutine(ItemFlipBackRoutine(s));
        }
        if (monsterSlotPrefab == null) return;
        bool added = false;
        foreach (var p in players)
        {
            if (p == null) continue;
            foreach (var list in new[] { p.activeItems, p.passiveItems })
                foreach (var it in list)
                {
                    if (it == null || !it.flipped || it.flipSideMonster == null) continue;
                    if (_itemSlots.Exists(s => s != null && s.ItemCard == it)) continue;
                    var slot = CreateItemSlot(p, it);
                    if (slot == null) continue;
                    _itemSlots.Add(slot);
                    added = true;
                    StartCoroutine(ItemFlipInRoutine(slot));
                }
        }
        if (added) _itemSlots.Sort((a, b) => (a.ItemOwner != null ? a.ItemOwner.playerId : 99).CompareTo(b.ItemOwner != null ? b.ItemOwner.playerId : 99));
        // El tablero se reacomoda (objetos nuevos, cambio de tamaño): el espacio sigue a la carta del objeto
        if (_itemSlots.Count > 0 && Time.unscaledTime >= _itemSlotPlaceAt)
        {
            _itemSlotPlaceAt = Time.unscaledTime + 0.5f;
            var template = monsterSlots.Count > 0 ? monsterSlots[0] : null;
            foreach (var s in _itemSlots)
            {
                if (s == null) continue;
                var top = s.GetTopCardObject();
                if (top != null && (DG.Tweening.DOTween.IsTweening(top.transform) || DG.Tweening.DOTween.IsTweening(s.transform))) continue; // a mitad de una animación
                PlaceItemSlotOnBoard(s, s.ItemOwner, s.ItemCard, template);
            }
        }
    }

    private float _itemSlotPlaceAt;
    private readonly HashSet<MonsterSlot> _itemSlotSorted = new HashSet<MonsterSlot>();
    private const float ItemFlipHalf = 0.18f;
    private readonly Dictionary<MonsterSlot, Vector3> _itemCardBaseScale = new Dictionary<MonsterSlot, Vector3>();
    /// <summary>Objetos dados vuelta: su carta en el tablero no se ve (ni se puede clicar) mientras está del lado del monstruo.</summary>
    private readonly Dictionary<CardData, PlayerData> _hiddenItems = new Dictionary<CardData, PlayerData>();

    private static SpriteRenderer FindItemRenderer(PlayerData owner, CardData item)
    {
        if (UIRegistry.Instance == null || owner == null || item == null) return null;
        if (!UIRegistry.Instance.TryGetPlayerBoard(owner.playerId, out var board) || board == null) return null;
        foreach (var pv in board.GetComponentsInChildren<PlayerItemPreview>(true))
            if (pv != null && ReferenceEquals(pv.Card, item)) return pv.GetComponent<SpriteRenderer>();
        return null;
    }

    // Al ocultar la carta del objeto se recuerda qué adornos estaban encendidos: al mostrarla se restauran SOLO esos
    // (antes se encendían todos, también el velo oscuro de "no se puede usar", y Anima Sola quedaba oscurecida)
    private static readonly Dictionary<SpriteRenderer, List<Renderer>> s_hiddenChildren = new Dictionary<SpriteRenderer, List<Renderer>>();

    private static void SetItemVisible(SpriteRenderer sr, bool on)
    {
        if (sr == null) return;
        var col = sr.GetComponent<Collider2D>();
        if (col != null) col.enabled = on;
        if (!on)
        {
            if (!s_hiddenChildren.TryGetValue(sr, out var list)) s_hiddenChildren[sr] = list = new List<Renderer>();
            foreach (var child in sr.GetComponentsInChildren<Renderer>(true))
                if (child != null && child != sr && child.enabled) { if (!list.Contains(child)) list.Add(child); child.enabled = false; } // contadores, halos
            sr.enabled = false;
            return;
        }
        sr.enabled = true;
        if (s_hiddenChildren.TryGetValue(sr, out var was))
        {
            foreach (var child in was) if (child != null) child.enabled = true;
            s_hiddenChildren.Remove(sr);
        }
        var stale = new List<SpriteRenderer>();
        foreach (var k in s_hiddenChildren.Keys) if (k == null) stale.Add(k);
        foreach (var k in stale) s_hiddenChildren.Remove(k);
    }

    /// <summary>El tablero vuelve a dibujar sus cartas a cada rato (RefreshItems / UpdateEternalItem): se mantiene oculta la del objeto dado vuelta.</summary>
    private void LateUpdate()
    {
        if (_hiddenItems.Count == 0) return;
        foreach (var kv in _hiddenItems)
        {
            var sr = FindItemRenderer(kv.Value, kv.Key);
            if (sr != null && sr.enabled) SetItemVisible(sr, false);
        }
    }

    /// <summary>Anima Sola → The Revenant: la carta del objeto gira (se angosta hasta desaparecer) y del otro lado aparece el monstruo.</summary>
    private System.Collections.IEnumerator ItemFlipInRoutine(MonsterSlot slot)
    {
        var item = slot.ItemCard; var owner = slot.ItemOwner;
        var card = slot.GetTopCardObject();
        Vector3 cardScale = card != null ? card.transform.localScale : Vector3.one;
        if (card != null) card.transform.localScale = new Vector3(0f, cardScale.y, cardScale.z);
        var itemSr = FindItemRenderer(owner, item);
        if (itemSr != null && itemSr.enabled)
        {
            var t = itemSr.transform;
            Vector3 s0 = t.localScale;
            yield return t.DOScaleX(0f, ItemFlipHalf).SetEase(Ease.InQuad).WaitForCompletion();
            if (t != null) t.localScale = s0; // queda oculta con su tamaño normal (para cuando vuelva)
        }
        if (item != null) _hiddenItems[item] = owner;
        if (itemSr != null) SetItemVisible(itemSr, false);
        if (slot == null || card == null) yield break;
        GameAudioHooks.PlayMonsterRevealed(slot.CurrentMonster); // The Revenant ruge al aparecer
        yield return card.transform.DOScaleX(cardScale.x, ItemFlipHalf).SetEase(Ease.OutQuad).WaitForCompletion();
        // El hover toma su escala base al empezar (cuando la carta estaba angosta por el giro): se le da la escala real
        if (card != null)
        {
            card.transform.localScale = cardScale;
            var wt = card.GetComponent<WorldTargetable>() ?? card.GetComponentInChildren<WorldTargetable>();
            if (wt != null) wt.SetBaseScale(wt.transform == card.transform ? cardScale : wt.transform.localScale);
        }
    }

    /// <summary>
    /// The Revenant → Anima Sola: The Revenant se quema de abajo hacia arriba por una línea de fuego; debajo, mientras se quema,
    /// ya se ve Anima Sola (derecha). Al terminar, Anima Sola gira a 90° para mostrar que está descargada.
    /// </summary>
    private System.Collections.IEnumerator ItemFlipBackRoutine(MonsterSlot slot)
    {
        var item = slot.ItemCard; var owner = slot.ItemOwner;
        var card = slot.GetTopCardObject();
        if (item != null) { _hiddenItems.Remove(item); TapRotationDriver.HeldUpright.Add(item); }
        var itemSr = FindItemRenderer(owner, item);
        if (itemSr != null)
        {
            var drv = itemSr.GetComponent<TapRotationDriver>();
            if (drv != null) drv.ForceAngle(0f); // derecha desde el primer cuadro (no asoma girada por debajo)
            SetItemVisible(itemSr, true);
        }
        if (slot != null && card != null)
            foreach (var r in slot.GetComponentsInChildren<Renderer>(true)) // lo del espacio que no es la carta (corazones de vida...): fuera
                if (r != null && !r.transform.IsChildOf(card.transform)) r.enabled = false;
        // Apenas The Revenant terminó de quemarse, Anima Sola gira sola a 90° (queda descargada), sin esperar a que se apague el humo
        System.Action release = () => { if (item != null) TapRotationDriver.HeldUpright.Remove(item); };
        if (card != null) { DOTween.Kill(card.transform); yield return CardBurnFx.Burn(card, 1.3f, release); }
        release();
        if (slot != null) { slot.ClearMonster(); Destroy(slot.gameObject); }
    }

    private MonsterSlot CreateItemSlot(PlayerData owner, CardData item)
    {
        var monster = ItemMonsterFor(item);
        if (monster == null) return null;
        var template = monsterSlots.Count > 0 ? monsterSlots[0] : null;
        var obj = Instantiate(monsterSlotPrefab, slotsContainer != null ? slotsContainer : transform);
        obj.name = "ItemMonsterSlot_" + item.cardName;
        if (template != null) { obj.transform.rotation = template.transform.rotation; obj.transform.localScale = template.transform.localScale; }
        var slot = obj.GetComponent<MonsterSlot>();
        if (slot == null) { Destroy(obj); return null; }
        slot.IsItemSlot = true;
        slot.ItemOwner = owner;
        slot.ItemCard = item;
        if (monster.sourceScriptableObject != null) monster.health = GameManager.MonsterMaxHealth(monster); // aparece con la vida completa
        var card = CreateMonsterCardObject(monster);
        if (card != null) { slot.SetMonster(monster, card); _itemCardBaseScale[slot] = card.transform.localScale; }
        PlaceItemSlotOnBoard(slot, owner, item, template);
        return slot;
    }

    private static Vector3 SpriteCenterWorld(SpriteRenderer sr) =>
        sr.sprite != null ? sr.transform.TransformPoint(sr.sprite.bounds.center) : sr.transform.position;

    /// <summary>The Revenant: el espacio va en el lugar de la carta del objeto en el tablero de su dueño (misma altura y giro que el tablero).</summary>
    private void PlaceItemSlotOnBoard(MonsterSlot slot, PlayerData owner, CardData item, MonsterSlot template)
    {
        var itemSr = FindItemRenderer(owner, item);
        var card = slot.GetTopCardObject();
        var cardSr = card != null ? card.GetComponent<SpriteRenderer>() : null;
        if (cardSr == null && card != null) cardSr = card.GetComponentInChildren<SpriteRenderer>();
        if (itemSr == null || cardSr == null || itemSr.sprite == null || cardSr.sprite == null)
        {
            // Sin la carta en el tablero (todavía no se dibujó): junto al mazo de habitaciones, como Gus
            var deck = GameObject.Find("MazoSalas");
            if (deck != null) slot.transform.position = deck.transform.position + new Vector3(-2.2f, 0f, 0f);
            return;
        }
        // El giro del tablero (no el de la carta: al activarse queda girada de costado)
        var boardRot = itemSr.transform.parent != null ? itemSr.transform.parent.rotation : itemSr.transform.rotation;
        slot.transform.rotation = boardRot;
        float want = itemSr.sprite.bounds.size.y * Mathf.Abs(itemSr.transform.lossyScale.y);
        // Tamaño de la carta SIN el agrandado del hover (antes el hover contaba como tamaño real y el espacio se achicaba)
        var cardBase = _itemCardBaseScale.TryGetValue(slot, out var bs) ? bs : card.transform.localScale;
        float parentY = card.transform.parent != null ? Mathf.Abs(card.transform.parent.lossyScale.y) : 1f;
        float innerY = cardSr.transform == card.transform ? 1f : Mathf.Abs(cardSr.transform.lossyScale.y / Mathf.Max(0.0001f, card.transform.lossyScale.y));
        float have = cardSr.sprite.bounds.size.y * parentY * Mathf.Abs(cardBase.y) * innerY;
        if (card.transform.localScale.x > 0.001f && have > 0.0001f && Mathf.Abs(want / have - 1f) > 0.01f) slot.transform.localScale *= want / have;
        Vector3 offset = slot.transform.position - SpriteCenterWorld(cardSr);
        Vector3 target = SpriteCenterWorld(itemSr);
        slot.transform.position = new Vector3(target.x + offset.x, target.y + offset.y, slot.transform.position.z);
        PlaceItemStats(card, cardSr);
        // Por encima de los demás objetos del tablero. Una sola vez: los órdenes se suman
        _itemSlotSorted.RemoveWhere(s => s == null);
        if (!_itemSlotSorted.Add(slot)) return;
        int baseOrder = itemSr.sortingOrder + 20;
        foreach (var r in slot.GetComponentsInChildren<Renderer>(true))
        {
            r.sortingLayerID = itemSr.sortingLayerID;
            r.sortingOrder = baseOrder + r.sortingOrder;
        }
        // Los textos e íconos de vida/dado/ataque van en Sorting Groups ("Textos", "Iconos"): es el grupo el que decide el orden,
        // no sus renderers. Sin subirlos también quedaban debajo de la carta (no se veían al ponerlas encima de ella)
        foreach (var sg in slot.GetComponentsInChildren<UnityEngine.Rendering.SortingGroup>(true))
        {
            sg.sortingLayerID = itemSr.sortingLayerID;
            sg.sortingOrder = baseOrder + sg.sortingOrder;
        }
    }

    /// <summary>
    /// The Revenant: la fila de vida/dado/ataque va justo debajo de la carta; si ahí se sale de la pantalla (tablero del borde), se sube
    /// un poco y queda sobre la parte de abajo de la carta. Se calcula en el espacio de la carta (sirve para tableros girados).
    /// </summary>
    private static void PlaceItemStats(GameObject cardObj, SpriteRenderer main)
    {
        if (cardObj == null || main == null || main.sprite == null) return;
        Transform stats = null;
        foreach (var t in cardObj.GetComponentsInChildren<Transform>(true)) if (t != null && t.name == "StatsContainer") { stats = t; break; }
        if (stats == null) return;
        var ct = main.transform;
        bool any = false; float minY = 0f, maxY = 0f, minX = 0f, maxX = 0f;
        foreach (var r in stats.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r == main) continue;
            Bounds lb; 
            if (r is SpriteRenderer sr) { if (sr.sprite == null) continue; lb = sr.sprite.bounds; }
            else { var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue; lb = mf.sharedMesh.bounds; }
            if (lb.size.sqrMagnitude < 1e-8f) continue;
            for (int k = 0; k < 4; k++)
            {
                var corner = new Vector3(k % 2 == 0 ? lb.min.x : lb.max.x, k < 2 ? lb.min.y : lb.max.y, 0f);
                var lp = ct.InverseTransformPoint(r.transform.TransformPoint(corner));
                if (!any) { minY = maxY = lp.y; minX = maxX = lp.x; any = true; }
                else { minY = Mathf.Min(minY, lp.y); maxY = Mathf.Max(maxY, lp.y); minX = Mathf.Min(minX, lp.x); maxX = Mathf.Max(maxX, lp.x); }
            }
        }
        if (!any) return;
        var cb = main.sprite.bounds;
        float gap = cb.size.y * 0.03f;
        float dy = (cb.min.y - gap) - maxY; // debajo de la carta
        var cam = Camera.main;
        // Tableros de la parte de abajo de la pantalla: debajo no se ven (los tapa la mano) → van encima de la carta
        bool bottomHalf = cam != null && cam.WorldToViewportPoint(ct.TransformPoint(cb.center)).y < 0.5f;
        if (bottomHalf) dy = (cb.max.y - cb.size.y * 0.03f) - maxY; // sobre la carta, en su parte de arriba: no se solapan con las del jugador
        else if (cam != null)
        {
            bool fits = true;
            foreach (var x in new[] { minX, maxX })
            {
                var vp = cam.WorldToViewportPoint(ct.TransformPoint(new Vector3(x, minY + dy, 0f)));
                if (vp.x < 0.005f || vp.x > 0.995f || vp.y < 0.005f || vp.y > 0.995f) fits = false;
            }
            if (!fits) dy = (cb.min.y + gap) - minY; // sin lugar: un poco encima, sobre la parte de abajo de la carta
        }
        if (bottomHalf)
        {
            // Sobre la carta: se dibujan por encima de ella (antes quedaban detrás y no se veían)
            // (por encima de TODO lo de la carta: arte, marco, texto; no solo del sprite principal)
            var rs = stats.GetComponentsInChildren<Renderer>(true);
            int cardTop = main.sortingOrder, minOrder = int.MaxValue;
            foreach (var r in cardObj.GetComponentsInChildren<Renderer>(true))
                if (r != null && !r.transform.IsChildOf(stats)) cardTop = Mathf.Max(cardTop, r.sortingOrder);
            foreach (var r in rs) if (r != null) { minOrder = Mathf.Min(minOrder, r.sortingOrder); r.sortingLayerID = main.sortingLayerID; }
            if (minOrder != int.MaxValue && minOrder <= cardTop)
            {
                int add = cardTop + 2 - minOrder;
                foreach (var r in rs) if (r != null) r.sortingOrder += add;
            }
            // Lo que cuenta son sus Sorting Groups: también por encima de la carta (manteniendo el orden entre ellos)
            var groups = stats.GetComponentsInChildren<UnityEngine.Rendering.SortingGroup>(true);
            int gMin = int.MaxValue;
            foreach (var sg in groups) if (sg != null) { gMin = Mathf.Min(gMin, sg.sortingOrder); sg.sortingLayerID = main.sortingLayerID; }
            if (gMin != int.MaxValue && gMin <= cardTop)
            {
                int add = cardTop + 2 - gMin;
                foreach (var sg in groups) if (sg != null) sg.sortingOrder += add;
            }
        }
        EnsureStatsBackdrop(stats, main);
        if (Mathf.Abs(dy) < 1e-4f) return;
        stats.position += ct.TransformVector(new Vector3(0f, dy, 0f));
    }

    /// <summary>
    /// The Revenant: barra oscura detrás de la fila de vida/dado/ataque para que se lea bien sobre cualquier fondo (también sobre la carta).
    /// Va dentro de la fila (se mueve y se oculta con ella), justo debajo de sus íconos y textos.
    /// </summary>
    private static void EnsureStatsBackdrop(Transform stats, SpriteRenderer main)
    {
        if (stats == null || main == null) return;
        Transform bd = stats.Find("StatsBackdrop");
        SpriteRenderer bsr;
        if (bd == null)
        {
            var ls = stats.lossyScale;
            if (Mathf.Abs(ls.x) < 1e-4f || Mathf.Abs(ls.y) < 1e-4f) return; // carta a mitad del giro (escala 0): se arma en el siguiente acomodo
            // Tamaño: lo que ocupan los íconos de la fila, en el espacio de la fila
            bool any = false; Vector3 mn = Vector3.zero, mx = Vector3.zero;
            foreach (var r in stats.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (r == null || r.sprite == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                var wb = r.bounds;
                for (int i = 0; i < 4; i++)
                {
                    var w = new Vector3((i & 1) == 0 ? wb.min.x : wb.max.x, (i & 2) == 0 ? wb.min.y : wb.max.y, wb.center.z);
                    var l = stats.InverseTransformPoint(w);
                    if (!any) { mn = mx = l; any = true; } else { mn = Vector3.Min(mn, l); mx = Vector3.Max(mx, l); }
                }
            }
            if (!any) return;
            var go = new GameObject("StatsBackdrop");
            bd = go.transform;
            bd.SetParent(stats, false);
            bsr = go.AddComponent<SpriteRenderer>();
            bsr.sprite = RoundedBarSprite();
            bsr.color = new Color(0f, 0f, 0f, 0.62f);
            Vector2 size = new Vector2(mx.x - mn.x, mx.y - mn.y);
            float pad = size.y * 0.18f;
            size += new Vector2(pad * 2f, pad * 2f);
            var sp = bsr.sprite.bounds.size;
            bd.localPosition = new Vector3((mn.x + mx.x) * 0.5f, (mn.y + mx.y) * 0.5f, 0f);
            bd.localRotation = Quaternion.identity;
            bd.localScale = new Vector3(size.x / sp.x, size.y / sp.y, 1f);
        }
        else bsr = bd.GetComponent<SpriteRenderer>();
        if (bsr == null) return;
        // Justo debajo de lo que dibuja la fila (sus Sorting Groups, o sus renderers si no tiene)
        int low = int.MaxValue;
        var groups = stats.GetComponentsInChildren<UnityEngine.Rendering.SortingGroup>(true);
        foreach (var sg in groups) if (sg != null) low = Mathf.Min(low, sg.sortingOrder);
        if (low == int.MaxValue)
            foreach (var r in stats.GetComponentsInChildren<Renderer>(true)) if (r != null && r != bsr) low = Mathf.Min(low, r.sortingOrder);
        if (low == int.MaxValue) low = main.sortingOrder + 1;
        bsr.sortingLayerID = main.sortingLayerID;
        bsr.sortingOrder = low - 1;
        bsr.maskInteraction = SpriteMaskInteraction.None;
    }

    private static Sprite s_roundedBar;
    private static Sprite RoundedBarSprite()
    {
        if (s_roundedBar != null) return s_roundedBar;
        const int W = 64, H = 32; const float R = 12f;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float cx = Mathf.Clamp(x + 0.5f, R, W - R), cy = Mathf.Clamp(y + 0.5f, R, H - R);
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                byte a = (byte)(Mathf.Clamp01(R - d + 0.5f) * 255f);
                px[y * W + x] = new Color32(255, 255, 255, a);
            }
        tex.SetPixels32(px); tex.Apply();
        s_roundedBar = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f);
        return s_roundedBar;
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
        if (slot == null || monsterCard == null || slot.IsSpecialSlot) return; // Gus: no se le pone nada encima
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
        if (slot.IsSpecialSlot) return; // el espacio de la habitación nunca se repone del mazo de monstruos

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
        if (slot == null || monsterCard == null || slot.IsSpecialSlot) return;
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
        if (slot.IsItemSlot) { GameManager.Instance?.DefeatItemMonster(slot, playerWhoDefeated); return; } // The Revenant (Anima Sola)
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
        foreach (var s in _itemSlots) if (s != null) list.Add(s); // The Revenant: después de Gus, por orden de asiento del dueño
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
