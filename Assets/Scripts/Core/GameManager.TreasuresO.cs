using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote O: Game Breaking Bug!, Lard, Hourglass, Head of the Keeper, Head of Krampus y Guppy's Eye.</summary>
public partial class GameManager
{
    internal const int KindGameBreakingBug = 84; // objeto del que tiró un 1 a re-rolear (tablero, se puede cancelar)
    internal const int KindHourglass = 85;       // objeto cargado a desactivar (tablero, se puede cancelar)

    // ---------------------------------------------------------------- Game Breaking Bug!

    internal bool HasRerollableItem(PlayerData p) => p != null && RerollableItemsOf(p).Count > 0;

    /// <summary>Game Breaking Bug!: un jugador tiró un 1 → el dueño puede re-rolear un objeto (no eterno) que ese jugador controle.</summary>
    internal void BeginGameBreakingBug(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var roller = CurrentTrigger != null ? CurrentTrigger.roller : null;
        if (roller == null) return;
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var c in RerollableItemsOf(roller)) opts.Add(new KeyValuePair<PlayerData, CardData>(roller, c));
        if (opts.Count == 0) return;
        BeginItemPick(owner, opts, idx =>
        {
            if (idx < 0 || idx >= opts.Count) return; // "puedes": no quiso
            var item = opts[idx].Value;
            LogGame($"{LogName(owner)} re-rolea {LogCard(item)} de {LogName(roller)} ({LogCardName("Game Breaking Bug!")})");
            RerollItem(roller, item);
        }, KindGameBreakingBug);
    }

    // ---------------------------------------------------------------- Lard

    /// <summary>Lard: cada vez que su dueño recibe daño, descarta una carta de Loot (la elige él).</summary>
    internal void LardDiscard(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient || LootInHand(p).Count == 0) return;
        LogGame($"{LogName(p)} descarta una carta de Loot ({LogCardName("Lard")})");
        BeginDiscardLootCount(p, 1);
    }

    // ---------------------------------------------------------------- Hourglass

    private List<KeyValuePair<PlayerData, CardData>> ChargedItemsAnywhere()
    {
        var list = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return list;
        foreach (var p in players)
        {
            if (p == null) continue;
            foreach (var c in p.activeItems)
                if (c != null && c.cardType == CardType.Treasure && !c.isPassive && c.isReady && c.itemActivationType == ItemActivationType.Active)
                    list.Add(new KeyValuePair<PlayerData, CardData>(p, c));
        }
        return list;
    }

    internal bool HasChargedItemAnywhere() => ChargedItemsAnywhere().Count > 0;

    /// <summary>Hourglass: un jugador tiró un 2 → el dueño puede desactivar (girar) un objeto cargado de cualquier jugador.</summary>
    internal void BeginHourglass(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = ChargedItemsAnywhere();
        if (opts.Count == 0) return;
        BeginItemPick(owner, opts, idx =>
        {
            if (idx < 0 || idx >= opts.Count) return; // "puedes": no quiso
            var kv = opts[idx];
            if (!kv.Value.isReady || !kv.Key.activeItems.Contains(kv.Value)) return;
            kv.Value.isReady = false;
            OnItemStateChanged?.Invoke(kv.Key, kv.Value);
            if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(kv.Key.playerId, out var board) && board != null) board.ForceRefreshItems();
            LogGame($"{LogName(owner)} desactiva {LogCard(kv.Value)} de {LogName(kv.Key)} ({LogCardName("Hourglass")})");
        }, KindHourglass);
    }

    // ---------------------------------------------------------------- Head of Krampus

    /// <summary>Head of Krampus: tira; 1-3 → 1 de daño a cada jugador; 4-6 → 1 de daño a cada monstruo.</summary>
    internal void HeadOfKrampus(PlayerData owner, CardData card)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        RollDice(6, v =>
        {
            if (v <= 3)
            {
                LogGame($"{LogName(owner)} saca {v}: 1 de daño a cada jugador ({LogCardName("Head of Krampus")})");
                _playerDamageSourceOverride = owner;
                try { foreach (var p in PlayersInTurnOrder()) if (p != null && p.health > 0) ChangePlayerHealth(p, -1); }
                finally { _playerDamageSourceOverride = null; }
            }
            else
            {
                LogGame($"{LogName(owner)} saca {v}: 1 de daño a cada monstruo ({LogCardName("Head of Krampus")})");
                MonsterDamageSourceOverride = owner;
                try { DamageAllMonsters(1); }
                finally { MonsterDamageSourceOverride = null; }
            }
        }, owner);
    }

    // ---------------------------------------------------------------- Head of the Keeper

    /// <summary>Quién causa el daño que recibe un JUGADOR: el atacante de un ataque a jugador, o el dueño de la carta/objeto que se resuelve. null si no se sabe (monstruos).</summary>
    private PlayerData _playerDamageSourceOverride;

    private PlayerData PlayerDamageSource(PlayerData victim)
    {
        if (_playerDamageSourceOverride != null) return _playerDamageSourceOverride != victim ? _playerDamageSourceOverride : null;
        var cur = Chain.CurrentLink;
        if (Chain.IsResolving && cur != null && cur.state == ChainLinkState.Resolving && cur.owner != null && cur.owner != victim
            && (cur.card == null || cur.card.cardType != CardType.Monster)) return cur.owner;
        if (pvpInProgress && GetCurrentPlayer() != victim) return GetCurrentPlayer();
        return null;
    }

    /// <summary>Head of the Keeper: el dueño causó daño (+1¢) / mató (+2¢). Entra en la cadena como un disparador.</summary>
    private void FireHeadOfKeeper(PlayerData source, int coins, string why)
    {
        if (source == null || NetworkPrototypeHelper.IsRemoteClient) return;
        CardData item = null;
        foreach (var c in source.passiveItems) if (c != null && !c.silenced && c.cardName == "Head of the Keeper") { item = c; break; }
        if (item == null) return;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = source, card = item, label = $"Head of the Keeper: gana {coins}¢ ({why})" };
        link.resolve = () => { ChangePlayerCoins(source, coins); return true; };
        PushChainLink(link);
    }

    /// <summary>Un monstruo recibió daño: si quien lo causó tiene Head of the Keeper, gana 1¢.</summary>
    private void HeadOfKeeperMonsterHit() => FireHeadOfKeeper(MonsterDamageSource(), 1, "causó daño");

    /// <summary>Un jugador recibió daño de otro jugador (o de su carta): +1¢; si lo mató, además +2¢.</summary>
    private void HeadOfKeeperPlayerHit(PlayerData victim, bool killed)
    {
        var src = PlayerDamageSource(victim);
        if (src == null) return;
        FireHeadOfKeeper(src, 1, "causó daño");
        if (killed) FireHeadOfKeeper(src, 2, $"mató a {victim.playerName}");
    }

    // ---------------------------------------------------------------- Guppy's Eye

    /// <summary>Guppy's Eye: 'viewer' puede ver la mano de los demás jugadores cuando quiera (sin avisar a nadie).</summary>
    public bool HasGuppysEye(PlayerData viewer) => HasItemNamed(viewer, "Guppy's Eye");

    /// <summary>Guppy's Eye: "todos los otros jugadores juegan con sus manos reveladas". La mano de 'target' está revelada si OTRO jugador controla Guppy's Eye (la del dueño no).</summary>
    public bool HandRevealedByGuppysEye(PlayerData target)
    {
        if (target == null || players == null) return false;
        foreach (var p in players) if (p != null && p != target && HasGuppysEye(p)) return true;
        return false;
    }

    /// <summary>Servidor: cartas de la mano de 'target' si está revelada por Guppy's Eye (cualquier otro jugador puede verla; null si no).</summary>
    internal List<CardData> GuppysEyeHand(PlayerData viewer, PlayerData target)
    {
        if (viewer == null || target == null || viewer == target || !HandRevealedByGuppysEye(target)) return null;
        return new List<CardData>(target.hand);
    }

    /// <summary>Muestra (solo en esta pantalla) la mano de 'target'. No se avisa a nadie.</summary>
    public void ShowGuppysEyeHandLocal(PlayerData target, List<CardData> cards)
    {
        var ui = CardDecisionPromptUI.Instance;
        if (ui == null || target == null || cards == null || IsCardDecisionOpen) return;
        string title = cards.Count == 0 ? $"Guppy's Eye\n<size=60%>{target.playerName} no tiene cartas en la mano</size>"
                                        : $"Guppy's Eye\n<size=60%>Mano de {target.playerName} (clic en una carta para verla)</size>";
        ui.ShowCardViewer(cards, title, "Cerrar", () => ui.Hide());
    }
}
