using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Habitaciones (lote 6): Shadow of Famine, White Champions (ver MonsterDiceBonus), The Mirror, Tax for the Mighty, Static Shock,
/// Splash Damage, Spoils of War, Spider Webs (ver RoomsB) y Shadow of War. Slot Machine y Shell Game son solo assets (tablas de tirada).
/// Toda la lógica corre en el servidor (u offline).
/// </summary>
public partial class GameManager
{
    internal const int KindMirror = 74;       // The Mirror: ¿pagar ♥ hasta quedar en 1?
    internal const int KindShadowOfWar = 75;  // Shadow of War: objeto no eterno propio a destruir (obligatorio)

    // ---------------------------------------------------------------- Shadow of Famine

    private readonly Dictionary<int, int> _turnLootPlays = new Dictionary<int, int>();  // cartas de Loot jugadas este turno, por jugador
    private readonly Dictionary<int, int> _turnAbilities = new Dictionary<int, int>();  // habilidades activadas este turno, por jugador
    private int _turnCountsSerial = -1;

    private void SyncTurnCounts()
    {
        if (_turnCountsSerial == _turnSerial) return;
        _turnCountsSerial = _turnSerial;
        _turnLootPlays.Clear();
        _turnAbilities.Clear();
    }

    private int TurnCount(Dictionary<int, int> d, PlayerData p) { SyncTurnCounts(); return p != null && d.TryGetValue(p.playerId, out var n) ? n : 0; }
    private void AddTurnCount(Dictionary<int, int> d, PlayerData p)
    {
        if (p == null) return;
        SyncTurnCounts();
        d[p.playerId] = TurnCount(d, p) + 1;
        OnFamineCountsChanged?.Invoke(p.playerId, TurnCount(_turnLootPlays, p), TurnCount(_turnAbilities, p)); // los clientes también bloquean (botones, mano)
    }

    /// <summary>Servidor → clientes: cuántas cartas de Loot jugó / habilidades activó un jugador este turno (playerId, loot, habilidades).</summary>
    public event System.Action<int, int, int> OnFamineCountsChanged;

    /// <summary>Cliente: copia de los contadores del turno (Shadow of Famine también bloquea en su pantalla).</summary>
    internal void Network_MirrorFamineCounts(int playerId, int loot, int abilities)
    {
        SyncTurnCounts();
        _turnLootPlays[playerId] = loot;
        _turnAbilities[playerId] = abilities;
        var p = players != null ? players.Find(x => x != null && x.playerId == playerId) : null;
        if (p != null) OnPlayerLootStateChanged?.Invoke(p);
    }

    private bool ShadowOfFamineActive => currentRoom != null && currentRoom.roomPassive == RoomPassive.ShadowOfFamine;

    /// <summary>Shadow of Famine: 'p' ya jugó una carta de Loot este turno.</summary>
    internal bool FamineBlocksLoot(PlayerData p) => ShadowOfFamineActive && TurnCount(_turnLootPlays, p) >= 1;

    /// <summary>Shadow of Famine: 'p' ya activó una habilidad este turno (objeto, personaje o habitación).</summary>
    internal bool FamineBlocksAbility(PlayerData p) => ShadowOfFamineActive && TurnCount(_turnAbilities, p) >= 1;

    private void CountLootPlayForRooms(PlayerData p) { if (!NetworkPrototypeHelper.IsRemoteClient) { AddTurnCount(_turnLootPlays, p); AddSocialGoal(0); /* Social Goals: juega 5 cartas de Loot */ } }

    /// <summary>Se activó una habilidad de 'item' (objeto, personaje o habitación): cuenta para Shadow of Famine; Static Shock daña al activar un objeto.</summary>
    private void OnAbilityActivatedForRooms(PlayerData owner, CardData item)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        AddTurnCount(_turnAbilities, owner);
        if (item == null || item.cardType != CardType.Treasure) return;
        if (currentRoom == null || currentRoom.roomPassive != RoomPassive.StaticShock || owner.health <= 0) return;
        var room = currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = owner, card = room, label = $"{room.cardName}: {owner.playerName} activó un objeto, recibe 1 de daño" };
        link.resolve = () => { if (owner.health > 0) ChangePlayerHealth(owner, -1); return true; };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- White Champions

    private int RoomMonsterDiceBonus => currentRoom != null && currentRoom.roomPassive == RoomPassive.WhiteChampions ? 1 : 0;

    // ---------------------------------------------------------------- The Mirror

    private PlayerData _mirrorPlayer;
    private readonly Dictionary<int, int> _mirrorBadgeTurn = new Dictionary<int, int>(); // jugador → turno (serial de ESTE proceso) en que pagó The Mirror

    /// <summary>Servidor → clientes: 'playerId' pagó The Mirror (icono del espejo hasta el final del turno).</summary>
    public event System.Action<int, bool> OnMirrorBuffChanged;

    /// <summary>¿Mostrar el icono de The Mirror en el tablero de 'p'? (pagó este turno)</summary>
    public bool MirrorBadgeActive(PlayerData p) => p != null && _mirrorBadgeTurn.TryGetValue(p.playerId, out var t) && t == _turnSerial;

    internal void Network_MirrorMirrorBuff(int playerId)
    {
        _mirrorBadgeTurn[playerId] = _turnSerial;
        var p = players != null ? players.Find(x => x != null && x.playerId == playerId) : null;
        if (p != null) OnPlayerLootStateChanged?.Invoke(p);
    }

    private CardData _mirrorCard; // la carta de The Mirror (la habitación puede cambiar en el turno: el bufo sigue)
    private int _mirrorTurn = -1;

    /// <summary>The Mirror: al inicio del turno, el activo puede pagar ♥ hasta quedar en 1; si lo hace, gana +1 tesoro por cada monstruo que muera este turno.</summary>
    internal void BeginMirror(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || p.health <= 1) return;
        var room = currentRoom;
        if (room == null) return;
        int turn = _turnSerial;
        BeginCardDecision(p, room, yes =>
        {
            if (!yes || p.health <= 1 || turn != _turnSerial) return;
            PayHealthCost(p, p.health - 1, false); // pagar vida: nunca se previene; no es daño
            _mirrorPlayer = p;
            _mirrorTurn = turn;
            _mirrorCard = room;
            _mirrorBadgeTurn[p.playerId] = _turnSerial;
            OnMirrorBuffChanged?.Invoke(p.playerId, true); // icono del espejo en su tablero hasta el final del turno
            OnPlayerLootStateChanged?.Invoke(p);
        }, KindMirror);
    }

    /// <summary>Murió un monstruo: The Mirror pagado este turno → +1 tesoro para quien pagó.</summary>
    private void FireMirrorMonsterDied()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || _mirrorPlayer == null || _mirrorTurn != _turnSerial || _mirrorPlayer != GetCurrentPlayer()) return;
        var p = _mirrorPlayer;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = p, card = _mirrorCard ?? currentRoom, label = $"The Mirror: {p.playerName} gana +1 tesoro" };
        link.resolve = () => { GrantTreasuresStaggered(p, 1); return true; };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Tax for the Mighty

    /// <summary>Tax for the Mighty: si alguien tiene almas y 'p' tiene más (o empata con más), debe pagar 2¢ a cada otro jugador para atacar.</summary>
    private int TaxForAttack(PlayerData p)
    {
        if (p == null || players == null || currentRoom == null || currentRoom.roomPassive != RoomPassive.TaxForTheMighty) return 0;
        bool anySoul = false;
        foreach (var o in players) if (o != null && o.souls > 0) { anySoul = true; break; }
        if (!anySoul) return 0;
        foreach (var o in players) if (o != null && o.souls > p.souls) return 0; // no es el de más almas
        int others = 0;
        foreach (var o in players) if (o != null && o != p) others++;
        return 2 * others;
    }

    /// <summary>No puede pagar el impuesto: no puede atacar (y "debe atacar" deja de obligarle).</summary>
    internal bool TaxUnaffordable(PlayerData p) { int t = TaxForAttack(p); return t > 0 && p.coins < t; }

    /// <summary>Al declarar un ataque: cobra el impuesto. Devuelve true si NO puede pagarlo (el ataque no se declara).</summary>
    private bool TaxBlocksAttack(PlayerData p)
    {
        int tax = TaxForAttack(p);
        if (tax <= 0 || NetworkPrototypeHelper.IsRemoteClient) return false;
        if (p.coins < tax)
        {
            ShowLocalHint($"Tax for the Mighty: necesitas {tax}¢ para atacar");
            if (RoomUI.Instance != null) RoomUI.Instance.PulseDenied(); // pulso rojo sobre la habitación: por eso no puede atacar
            OnRoomDeniedPulse?.Invoke();
            return true;
        }
        ChangePlayerCoins(p, -tax);
        foreach (var o in PlayersInTurnOrder()) if (o != null && o != p) ChangePlayerCoins(o, 2);
        return false;
    }

    /// <summary>Servidor → clientes: pulso rojo sobre la habitación (Tax for the Mighty impidió un ataque).</summary>
    public event System.Action OnRoomDeniedPulse;

    // ---------------------------------------------------------------- Splash Damage

    /// <summary>Quien causa el daño a un monstruo cuando no se puede deducir (unidos de Gus).</summary>
    internal PlayerData MonsterDamageSourceOverride;

    private PlayerData MonsterDamageSource()
    {
        if (MonsterDamageSourceOverride != null) return MonsterDamageSourceOverride;
        var cur = Chain.CurrentLink;
        // carta / objeto / tirada que se está resolviendo AHORA (no el eslabón anterior que sigue marcado durante la pausa entre eslabones)
        if (Chain.IsResolving && cur != null && cur.state == ChainLinkState.Resolving && cur.owner != null) return cur.owner;
        if (isInCombat && combatPlayer != null) return combatPlayer;
        return GetCurrentPlayer();
    }

    /// <summary>Jugador vivo a la izquierda de 'p' (el anterior en turno), sin contar a 'p'.</summary>
    private PlayerData LeftOf(PlayerData p)
    {
        if (p == null || players == null) return null;
        int n = players.Count, i = players.IndexOf(p);
        if (n < 2 || i < 0) return null;
        for (int k = 0; k < n - 1; k++)
        {
            i = ((i - 1) % n + n) % n;
            var o = players[i];
            if (o != null && o != p && o.health > 0) return o;
        }
        return null;
    }

    /// <summary>Splash Damage: un jugador causó daño a un monstruo → causa 1 de daño al jugador de su izquierda.</summary>
    private void FireSplashDamage()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || currentRoom == null || currentRoom.roomPassive != RoomPassive.SplashDamage) return;
        var source = MonsterDamageSource();
        var target = LeftOf(source);
        if (source == null || target == null) return;
        var room = currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = source, card = room, label = $"{room.cardName}: {source.playerName} causa 1 de daño a {target.playerName}" };
        link.resolve = () => { if (target.health > 0) ChangePlayerHealth(target, -1); return true; };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Spoils of War

    private void FireSpoilsOfWar(PlayerData dead)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || dead == null || currentRoom == null || currentRoom.roomPassive != RoomPassive.SpoilsOfWar) return;
        var room = currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = GetCurrentPlayer() ?? dead, card = room, label = $"{room.cardName}: cada otro jugador lootea 1" };
        link.resolve = () =>
        {
            var others = new List<PlayerData>();
            foreach (var o in PlayersInTurnOrder()) if (o != null && o != dead) others.Add(o);
            DealLootCards(others, 1);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Shadow of War

    /// <summary>Shadow of War: antes de pagar la pena de muerte, quien murió destruye un objeto no eterno que controle (lo elige; obligatorio).</summary>
    private IEnumerator ShadowOfWarRoutine(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || currentRoom == null || currentRoom.roomPassive != RoomPassive.ShadowOfWar) yield break;
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var c in p.activeItems) if (c != null && !c.isEternal && !c.hiddenCurse && c.cardType != CardType.Soul && !IsCurse(c)) opts.Add(new KeyValuePair<PlayerData, CardData>(p, c));
        foreach (var c in p.passiveItems) if (c != null && !c.isEternal && !c.hiddenCurse && c.cardType != CardType.Soul && !IsCurse(c)) opts.Add(new KeyValuePair<PlayerData, CardData>(p, c));
        if (opts.Count == 0) yield break;
        CardData pick = null;
        if (opts.Count == 1) pick = opts[0].Value;
        else
        {
            bool done = false;
            BeginItemPick(p, opts, i => { pick = opts[i >= 0 && i < opts.Count ? i : Random.Range(0, opts.Count)].Value; done = true; }, KindShadowOfWar);
            float w = 0f;
            while (!done && w < 90f) { w += Time.unscaledDeltaTime; yield return null; }
            if (pick == null) pick = opts[0].Value;
        }
        if (pick != null && (p.activeItems.Contains(pick) || p.passiveItems.Contains(pick)))
        {
            Debug.Log($"[Rooms][DIAG] Shadow of War: {p.playerName} destruye {pick.cardName}");
            DiscardOwnedItem(p, pick);
            yield return new WaitForSeconds(1.0f);
        }
    }
}
