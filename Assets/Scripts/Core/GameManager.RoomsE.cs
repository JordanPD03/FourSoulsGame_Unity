using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Habitaciones (lote 5): Samson's Blessing, Restock Machine, Red Vise (ver RoomsB), Red Champions, Planetarium, Pity for the Poor,
/// Might for the Meek, Maggy's Blessing, Laser Eye!, Key Master, Isaac's Blessing, Heavy Is the Head y Haunted!.
/// Salvo los bonos de vida (que cada proceso deriva de la habitación), toda la lógica corre en el servidor (u offline).
/// </summary>
public partial class GameManager
{
    internal const int KindIsaacsBlessing = 71; // Isaac's Blessing: ¿re-tirar el 1 / 6?
    internal const int KindPlanetarium = 72;    // Planetarium: ¿ganar +1 tesoro?
    internal const int KindHeavyHead = 73;      // Heavy Is the Head: el único objeto que se recarga
    internal const int ChoiceSetRestock = 24;   // Restock Machine: tienda o monstruos al descarte

    // ---------------------------------------------------------------- Comparaciones (almas / objetos)

    /// <summary>Pity for the Poor / Might for the Meek: 'p' es el jugador con menos almas (o empatado con menos).</summary>
    internal bool HasFewestSouls(PlayerData p)
    {
        if (p == null || players == null) return false;
        foreach (var o in players) if (o != null && o.souls < p.souls) return false;
        return true;
    }

    /// <summary>Objetos que controla 'p' (activos y pasivos; sin almas ni maldiciones).</summary>
    internal static int ItemCountOf(PlayerData p)
    {
        if (p == null) return 0;
        int n = 0;
        foreach (var c in p.activeItems) if (c != null && c.cardType != CardType.Soul && !IsCurse(c)) n++;
        foreach (var c in p.passiveItems) if (c != null && c.cardType != CardType.Soul && !IsCurse(c)) n++;
        return n;
    }

    /// <summary>Heavy Is the Head: 'p' es el jugador que controla más objetos (o empatado con más).</summary>
    internal bool HasMostItems(PlayerData p)
    {
        if (p == null || players == null) return false;
        int mine = ItemCountOf(p);
        foreach (var o in players) if (o != null && ItemCountOf(o) > mine) return false;
        return true;
    }

    // ---------------------------------------------------------------- Bonos de ataque / vida (Samson's, Maggy's, Might for the Meek)

    /// <summary>+N de ataque que da la habitación a 'p' (se suma en PassiveAttackBonusOf).</summary>
    internal static int RoomAttackBonusOf(PlayerData p)
    {
        var gm = Instance;
        if (gm == null || p == null || gm.currentRoom == null) return 0;
        var rp = gm.currentRoom.roomPassive;
        if (rp == RoomPassive.SamsonsBlessing) return 1;
        if (rp == RoomPassive.MightForTheMeek && gm.HasFewestSouls(p)) return 1;
        return 0;
    }

    /// <summary>Maggy's Blessing: +1 de vida máxima a cada jugador (se suma en ReconcilePassiveMaxHealth, en todos los procesos).</summary>
    private int RoomMaxHealthBonusOf(PlayerData p) =>
        p != null && currentRoom != null && currentRoom.roomPassive == RoomPassive.MaggysBlessing ? 1 : 0;

    private bool _meekGranted; // Might for the Meek: el ataque adicional de este turno ya se dio

    /// <summary>Might for the Meek: el activo con menos almas puede atacar una vez adicional en su turno (espada dorada).</summary>
    private void ApplyMeekExtraAttack(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || p != GetCurrentPlayer() || _meekGranted) return;
        if (currentRoom == null || currentRoom.roomPassive != RoomPassive.MightForTheMeek || !HasFewestSouls(p)) return;
        _meekGranted = true;
        GrantExtraAttack(p, 1, false, false);
    }

    // ---------------------------------------------------------------- Red Champions (+1 de vida a los monstruos)

    /// <summary>Vida máxima de un monstruo: la impresa más el bono de la habitación (Red Champions).</summary>
    public static int MonsterMaxHealth(CardData m)
    {
        if (m == null) return 0;
        int printed = m.sourceScriptableObject != null ? m.sourceScriptableObject.health : m.health;
        return printed + Mathf.Max(0, m.roomHealthBonus);
    }

    private static bool RedChampionsApplies(CardData m) =>
        m != null && (m.cardType == CardType.Monster || m.cardType == CardType.Boss) && m.monsterKind == MonsterKind.Normal
        && m.sourceScriptableObject != null && m.sourceScriptableObject.health > 0;

    private int RoomMonsterHealthBonusWanted => currentRoom != null && currentRoom.roomPassive == RoomPassive.RedChampions ? 1 : 0;

    private readonly HashSet<CardData> _roomHpBuffed = new HashSet<CardData>();
    private readonly List<CardData> _roomHpInPlay = new List<CardData>();
    private readonly List<CardData> _roomHpGone = new List<CardData>();

    /// <summary>
    /// Cada frame, en TODOS los procesos (la habitación se refleja por red): suma/resta el +1♥ de Red Champions a cada monstruo en juego
    /// (también los tapados). Los que salen de juego pierden el bono. Las instantáneas de vida del servidor ya lo incluyen (MarkRoomHealthSynced).
    /// </summary>
    private void ReconcileRoomMonsterHealth()
    {
        var mgr = MonsterSlotManager.Instance;
        if (mgr == null) return;
        int want = RoomMonsterHealthBonusWanted;
        if (want == 0 && _roomHpBuffed.Count == 0) return;
        _roomHpInPlay.Clear();
        foreach (var slot in mgr.GetAllSlots())
        {
            if (slot == null || slot.IsRoomSlot) continue;
            int from = _roomHpInPlay.Count;
            slot.CollectMonsterData(_roomHpInPlay);
            bool changed = false;
            for (int i = from; i < _roomHpInPlay.Count; i++)
            {
                var m = _roomHpInPlay[i];
                if (!RedChampionsApplies(m)) continue;
                int delta = want - m.roomHealthBonus;
                if (delta == 0) continue;
                if (delta > 0 && m.health <= 0) continue; // muriendo: no revive
                m.roomHealthBonus = want;
                if (m.health > 0) m.health = Mathf.Max(1, m.health + delta);
                if (want > 0) _roomHpBuffed.Add(m); else _roomHpBuffed.Remove(m);
                changed = true;
            }
            if (changed) slot.UpdateHealthDisplay();
        }
        if (_roomHpBuffed.Count == 0) return;
        _roomHpGone.Clear();
        foreach (var m in _roomHpBuffed) if (m == null || !_roomHpInPlay.Contains(m)) _roomHpGone.Add(m);
        foreach (var m in _roomHpGone)
        {
            _roomHpBuffed.Remove(m);
            if (m == null || m.roomHealthBonus == 0) continue;
            m.roomHealthBonus = 0;
            int max = MonsterMaxHealth(m);
            if (m.health > max) m.health = max;
        }
    }

    /// <summary>Cliente: llegó la vida real de 'm' desde el servidor (ya incluye el bono de Red Champions): no se vuelve a sumar.</summary>
    internal static void MarkRoomHealthSynced(CardData m)
    {
        var gm = Instance;
        if (gm == null || !RedChampionsApplies(m)) return;
        int want = gm.RoomMonsterHealthBonusWanted;
        m.roomHealthBonus = want;
        if (want > 0) gm._roomHpBuffed.Add(m); else gm._roomHpBuffed.Remove(m);
    }

    // ---------------------------------------------------------------- Pity for the Poor

    private bool _pityUsed; // ya se compró el objeto por 0¢ este turno

    /// <summary>Pity for the Poor: el activo con menos almas compra su primer objeto de la tienda del turno por 0¢.</summary>
    internal bool IsPityFree(PlayerData buyer, bool fromDeck)
    {
        if (fromDeck || buyer == null || buyer != GetCurrentPlayer() || _pityUsed) return false;
        if (currentRoom == null || currentRoom.roomPassive != RoomPassive.PityForThePoor || !HasFewestSouls(buyer)) return false;
        if (NetworkPrototypeHelper.IsRemoteClient && _purchasesThisTurn > 0) return false; // el cliente no sabe si ya la usó: tras comprar ya no se muestra
        return true;
    }

    // ---------------------------------------------------------------- Laser Eye! / Haunted!

    /// <summary>Laser Eye!: 'p' looteó (una vez por efecto de lootear): recibe 1 de daño (entra en la cadena).</summary>
    internal void FireLaserEye(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || p.health <= 0) return;
        if (currentRoom == null || currentRoom.roomPassive != RoomPassive.LaserEye) return;
        var room = currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = p, card = room, label = $"{room.cardName}: {p.playerName} looteó, recibe 1 de daño" };
        link.resolve = () => { if (p.health > 0) ChangePlayerHealth(p, -1); return true; };
        PushChainLink(link);
    }

    /// <summary>Haunted!: 'p' ganó un alma: salta su próximo turno.</summary>
    private void FireHaunted(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null) return;
        if (currentRoom == null || currentRoom.roomPassive != RoomPassive.Haunted) return;
        var room = currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = p, card = room, label = $"{room.cardName}: {p.playerName} salta su próximo turno" };
        link.resolve = () =>
        {
            p.skipTurns = Mathf.Min(3, p.skipTurns + 1); // viaja en 2 bits (ver Network_MirrorLootState)
            OnPlayerLootStateChanged?.Invoke(p);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Isaac's Blessing

    /// <summary>Isaac's Blessing: una tirada (de 6 caras) salió 1 o 6: quien tiró puede volver a tirarla. También tras cada re-tirada.</summary>
    private void FireIsaacsBlessing(ChainLink roll)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || roll == null || roll.sides != 6) return;
        if (currentRoom == null || currentRoom.roomPassive != RoomPassive.IsaacsBlessing) return;
        if (roll.rollValue != 1 && roll.rollValue != 6) return;
        var roller = roll.owner ?? GetCurrentPlayer();
        if (roller == null) return;
        var room = currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = roller, card = room, label = $"{room.cardName}: {roller.playerName} puede re-tirar su {roll.rollValue}" };
        link.resolve = () =>
        {
            if (roll.state != ChainLinkState.Pending || (roll.rollValue != 1 && roll.rollValue != 6)) return true; // ya no es un 1 ni un 6
            BeginCardDecision(roller, room, yes => { if (yes) RerollRollLink(roll); }, KindIsaacsBlessing);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Heavy Is the Head

    private List<CardData> _heavyHeadPending; // objetos agotados que esperan elegir cuál se recarga

    /// <summary>¿El paso de recarga de 'p' está limitado a un objeto?</summary>
    private bool HeavyHeadLimits(PlayerData p) =>
        !NetworkPrototypeHelper.IsRemoteClient && p != null && (FatigueCurseOf(p) != null || (currentRoom != null && currentRoom.roomPassive == RoomPassive.HeavyIsTheHead && HasMostItems(p)));

    /// <summary>Curse of Fatigue de 'p' (no recarga más de 1 objeto en su paso de recarga), o null.</summary>
    private static CardData FatigueCurseOf(PlayerData p)
    {
        if (p == null) return null;
        foreach (var c in p.passiveItems) if (c != null && c.rechargeOnlyOne) return c;
        foreach (var c in p.activeItems) if (c != null && c.rechargeOnlyOne) return c;
        return null;
    }

    /// <summary>Tras el looteo de inicio de turno: el activo elige en su tablero el único objeto que recarga (sin elegir a tiempo, el primero).</summary>
    private void PushHeavyHeadRecharge(PlayerData p)
    {
        var pending = _heavyHeadPending;
        _heavyHeadPending = null;
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || pending == null || pending.Count == 0) return;
        var fatigue = FatigueCurseOf(p);
        var room = fatigue ?? currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = p, card = room, label = $"{(fatigue != null ? fatigue.cardName : "Heavy Is the Head")}: recarga solo un objeto" };
        link.resolve = () =>
        {
            var opts = new List<KeyValuePair<PlayerData, CardData>>();
            foreach (var it in pending) if (it != null && !it.isReady && p.activeItems.Contains(it)) opts.Add(new KeyValuePair<PlayerData, CardData>(p, it));
            if (opts.Count == 0) return true;
            if (opts.Count == 1) { RechargeItemCard(p, opts[0].Value); return true; }
            BeginItemPick(p, opts, i => RechargeItemCard(p, opts[i >= 0 && i < opts.Count ? i : 0].Value), KindHeavyHead);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Key Master / Restock Machine / Planetarium

    private static bool IsKeyCard(CardData c) => c != null && !string.IsNullOrEmpty(c.cardName) && Regex.IsMatch(c.cardName, @"\bkeys?\b", RegexOptions.IgnoreCase); // no cuenta "Keeper"

    /// <summary>Key Master: tira (3 veces si la carta descartada tiene "Key" en su nombre). 5-6: gana +1 tesoro.</summary>
    internal void BeginKeyMaster(PlayerData p, CardData discarded)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null) return;
        int rolls = IsKeyCard(discarded) ? 3 : 1;
        Debug.Log($"[Rooms][DIAG] Key Master: {p.playerName} descartó {(discarded != null ? discarded.cardName : "?")} -> {rolls} tirada(s)");
        KeyMasterRoll(p, rolls);
    }

    private void KeyMasterRoll(PlayerData p, int left)
    {
        if (left <= 0 || p == null) return;
        RollDice(6, v =>
        {
            bool won = v >= 5;
            if (won) GrantTreasuresStaggered(p, 1);
            if (left > 1) StartCoroutine(Busy(KeyMasterNextRoll(p, left - 1, won)));
        }, p);
    }

    /// <summary>La siguiente tirada espera a que el tesoro ganado termine su animación.</summary>
    private IEnumerator KeyMasterNextRoll(PlayerData p, int left, bool waitTreasure)
    {
        if (waitTreasure)
        {
            yield return new WaitForSeconds(0.3f);
            float w = 0f;
            while (TreasureRevealActive && w < 8f) { w += GameClock.DeltaTime; yield return null; }
            yield return new WaitForSeconds(0.5f);
        }
        KeyMasterRoll(p, left);
    }

    /// <summary>Restock Machine: pon cada objeto de la tienda o cada monstruo que no esté siendo atacado en el descarte (elige quien la usó).</summary>
    internal void BeginRestockMachine(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null) return;
        BeginChoice(p, ChoiceSetRestock, 0, idx =>
        {
            if (idx == 1) DiscardEveryMonsterInPlay(); // ya respeta el monstruo en combate y a Gus
            else DiscardWholeShop();                   // sin elegir a tiempo: la tienda
        });
    }

    /// <summary>Planetarium: al inicio del turno, el jugador activo puede ganar +1 tesoro.</summary>
    internal void BeginPlanetarium(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null) return;
        var room = currentRoom;
        if (room == null) { GrantTreasuresStaggered(p, 1); return; }
        BeginCardDecision(p, room, yes => { if (yes) GrantTreasuresStaggered(p, 1); }, KindPlanetarium);
    }
}
