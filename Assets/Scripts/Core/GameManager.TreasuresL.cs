using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote L: The Poop, The Polaroid, Trinity Shield, Two of Clubs, There's Options, The Shovel (y el límite de compras).</summary>
public partial class GameManager
{
    internal const int KindShovelMonster = 53;   // The Shovel: monstruo (no evento) del descarte que vuelve a la cima del mazo
    internal const int KindTwoOfClubs = 54;      // Two of Clubs: jugador que lootea el doble

    // ---------------------------------------------------------------- Compras por turno (There's Options)

    private int _purchasesThisTurn;
    public int PurchasesThisTurn => _purchasesThisTurn;

    /// <summary>Servidor: cambió la cantidad de compras hechas en este turno (los clientes la copian para habilitar/deshabilitar comprar).</summary>
    public event System.Action<int> OnPurchasesChanged;

    /// <summary>Regla: se puede comprar 1 tesoro por turno (tienda o mazo); cada There's Options da una compra más.</summary>
    public int MaxPurchasesPerTurn(PlayerData p) => 1 + CountItemsNamed(p, "There's Options") + CountItemsNamed(p, "More Options");

    private static int CountItemsNamed(PlayerData p, string name)
    {
        if (p == null) return 0;
        int n = 0;
        foreach (var c in p.passiveItems) if (c != null && !c.silenced && c.cardName == name && c.cardType != CardType.Soul) n++;
        foreach (var c in p.activeItems) if (c != null && !c.silenced && c.cardName == name && c.cardType != CardType.Soul) n++;
        return n;
    }

    private void RegisterPurchase()
    {
        _purchasesThisTurn++;
        OnPurchasesChanged?.Invoke(_purchasesThisTurn);
        AddSocialGoal(3); // Social Goals: compra 3 veces
    }

    private void ResetPurchases()
    {
        _purchasesThisTurn = 0;
        _pityUsed = false; // Pity for the Poor: un objeto gratis por turno
        if (!NetworkPrototypeHelper.IsRemoteClient) OnPurchasesChanged?.Invoke(0);
    }

    internal void Network_MirrorPurchases(int n) => _purchasesThisTurn = n;

    // ---------------------------------------------------------------- There's Options: mirar la cima del mazo de Tesoros

    /// <summary>El jugador activo tiene There's Options: puede mirar la cima del mazo de Tesoros cuando quiera durante su turno.</summary>
    public bool CanPeekTreasureTop(PlayerData p) =>
        p != null && p == GetCurrentPlayer() && p.health > 0 && CountItemsNamed(p, "There's Options") > 0 && !IsGameOver;

    /// <summary>Servidor: muestra (solo a 'p') la carta de la cima del mazo de Tesoros. No entra en la cadena.</summary>
    internal void BeginTreasurePeek(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || !CanPeekTreasureTop(p) || _cardDecision != null) return;
        var top = PeekTopCard(DeckType.Treasure);
        if (top == null) return;
        BeginCardDecision(p, top, _ => { }, 12);
    }

    // ---------------------------------------------------------------- Trinity Shield

    /// <summary>Trinity Shield: en el turno de su dueño, los otros jugadores no pueden jugar Loot ni activar objetos.</summary>
    public bool TrinityShieldBlocks(PlayerData p)
    {
        var cur = GetCurrentPlayer();
        return p != null && cur != null && cur != p && cur.health > 0 && TurnShieldActive(cur);
    }

    /// <summary>¿'p' tiene el escudo del turno? (Trinity Shield, o Get Out of Jail Card hasta el final del turno). Lo que ya está en la cadena no se cancela.</summary>
    public bool TurnShieldActive(PlayerData p) => p != null && (p.jailShield || CountItemsNamed(p, "Trinity Shield") > 0);

    /// <summary>Get Out of Jail Card: solo en tu turno activo; hasta el final del turno nadie más juega Loot ni activa objetos.</summary>
    internal void ActivateJailShield(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (GetCurrentPlayer() != p) { Debug.Log("[Get Out of Jail Card] Solo funciona en tu turno"); return; }
        p.jailShield = true;
        LogGame($"{LogName(p)}: los otros jugadores no pueden jugar Loot ni activar objetos hasta el final del turno ({LogCardName("Get Out of Jail Card")})");
        OnPlayerLootStateChanged?.Invoke(p);
    }

    // ---------------------------------------------------------------- Two of Clubs

    /// <summary>Cuántas veces se multiplica por 2 lo que lootea 'p' (Two of Clubs, hasta el final del turno).</summary>
    internal int LootMultiplier(PlayerData p) => p != null && p.doubleLootStacks > 0 ? (1 << Mathf.Min(p.doubleLootStacks, 3)) : 1;

    internal void ClearDoubleLoot()
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var p in players)
            if (p != null && p.doubleLootStacks != 0) { p.doubleLootStacks = 0; OnPlayerLootStateChanged?.Invoke(p); }
    }

    internal void BeginTwoOfClubs(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var p in players) if (p != null && p.health > 0) opts.Add(p);
        if (opts.Count == 0) return;
        BeginPlayerPick(owner, opts, i =>
        {
            if (i < 0 || i >= opts.Count) return;
            var who = opts[i];
            who.doubleLootStacks = Mathf.Min(who.doubleLootStacks + 1, 3);
            OnPlayerLootStateChanged?.Invoke(who); // buff "x2" en su tablero (también en los clientes)
        }, KindTwoOfClubs);
    }

    // ---------------------------------------------------------------- The Polaroid

    internal bool PolaroidReady(PlayerData p) => p != null && LootInHand(p).Count == 0;

    internal void ResolvePolaroid(PlayerData p)
    {
        if (!PolaroidReady(p)) return;
        LootHoldingChain(p, 2);
    }

    // ---------------------------------------------------------------- The Shovel

    private List<CardData> ShovelOptions()
    {
        var list = new List<CardData>();
        var pile = GetDiscardPile(CardType.Monster);
        if (pile == null) return list;
        for (int i = pile.Count - 1; i >= 0; i--) // la más reciente primero
        {
            var c = pile[i];
            if (c != null && c.monsterKind != MonsterKind.Event) list.Add(c);
        }
        return list;
    }

    internal bool HasShovelTarget() => ShovelOptions().Count > 0;

    /// <summary>The Shovel: elige una carta de monstruo (no evento) del descarte y ponla sobre la cima del mazo de monstruos.</summary>
    internal void BeginShovel(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = ShovelOptions();
        if (opts.Count == 0) return;
        BeginCardPick(owner, opts, i =>
        {
            if (i < 0 || i >= opts.Count) i = 0; // sin respuesta: la más reciente
            var c = opts[i];
            var pile = GetDiscardPile(CardType.Monster);
            if (pile == null || !pile.Remove(c)) return;
            ResetMonsterToPrinted(c); // vuelve sano
            GetDeck(DeckType.Monster).Insert(0, c); // cima del mazo de monstruos = índice 0
            OnPileMoved?.Invoke(1, (int)CardType.Monster, c.cardId);
            StartCoroutine(Busy(PileMoveVisualRoutine(1, c, CardType.Monster)));
        }, KindShovelMonster);
    }
}
