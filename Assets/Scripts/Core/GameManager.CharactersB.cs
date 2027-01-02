using System.Collections.Generic;
using UnityEngine;

/// <summary>Personajes del lote B: Apollyon (Void), The Lost (Holy Mantle), Azazel (Lord of the Pit), The Keeper (Wooden Nickel).</summary>
public partial class GameManager
{
    internal const int ChoiceSetVoid = 25;        // Void: ¿monstruo o tienda?
    internal const int ChoiceSetVoidMonster = 26; // Void: monstruo (no atacado) al descarte
    internal const int KindVoidShop = 76;         // Void: objeto de la tienda al descarte (tablero)

    // ---------------------------------------------------------------- Lord of the Pit

    /// <summary>¿Hay un ataque en curso (a un monstruo o a un jugador) que se pueda cancelar?</summary>
    internal bool HasAttackToCancel() => isInCombat || pvpInProgress;

    /// <summary>
    /// Lord of the Pit: se elige la tirada de ataque pendiente a cancelar (con una sola, esa; sin ninguna, el ataque en curso).
    /// - Tirada de un jugador unido contra Gus: solo se cancela ESA tirada; el unido sigue en el combate y no gana ataques (no es su turno).
    /// - Tirada del atacante (o sin tirada): se cancela todo el ataque; el atacante puede atacar una vez adicional (a lo que quiera).
    /// </summary>
    internal void CancelCurrentAttack()
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        bool picked = PickRollLink(null, l => l.rollCategory == RollCatAttack, l =>
        {
            if (isInCombat && l.owner != null && l.owner != combatPlayer && _gusHelpers.Contains(l.owner))
            {
                Chain.Cancel(l.id, Chain.CurrentLink, null);
                Debug.Log($"[Lord of the Pit] Se cancela solo la tirada de ataque de {l.owner.playerName} (unido contra Gus)");
                return;
            }
            CancelWholeAttack();
        });
        if (!picked) CancelWholeAttack();
    }

    private void CancelWholeAttack(bool grantExtraAttack = true)
    {
        foreach (var l in new List<ChainLink>(Chain.Links))
            if (l != null && l.state == ChainLinkState.Pending && l.kind == ChainLinkKind.Roll && l.rollCategory == RollCatAttack)
                Chain.Cancel(l.id, Chain.CurrentLink, null);
        PlayerData attacker = null;
        if (isInCombat)
        {
            attacker = combatPlayer;
            Debug.Log($"[Lord of the Pit] Se cancela el ataque de {attacker?.playerName}");
            EndCombat(monsterDefeated: false, playerDefeated: false);
        }
        else if (pvpInProgress)
        {
            attacker = GetCurrentPlayer();
            Debug.Log($"[Lord of the Pit] Se cancela el ataque a un jugador de {attacker?.playerName}");
            _pvpCancelled = true;
        }
        if (grantExtraAttack && attacker != null && attacker.health > 0) GrantExtraAttack(attacker, 1); // The Bible ("cancela tu ataque") no da otro
    }

    private bool _pvpCancelled;

    // ---------------------------------------------------------------- Void

    private List<int> VoidMonsterSlots()
    {
        var list = new List<int>();
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (all == null) return list;
        foreach (var i in SpiderModSlots()) if (i >= 0 && i < all.Count && all[i] != null && !all[i].IsSpecialSlot) list.Add(i);
        return list;
    }

    internal bool HasVoidDiscardTarget() => VoidMonsterSlots().Count > 0 || RestockSlots().Count > 0;

    /// <summary>Void: un monstruo que no esté siendo atacado o un objeto de la tienda va al descarte (su espacio se repone).</summary>
    internal void BeginVoidDiscard(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        bool m = VoidMonsterSlots().Count > 0, s = RestockSlots().Count > 0;
        if (m && s) BeginChoice(owner, ChoiceSetVoid, 3, idx => { if (idx == 1) BeginVoidShop(owner); else BeginVoidMonster(owner); });
        else if (m) BeginVoidMonster(owner);
        else if (s) BeginVoidShop(owner);
    }

    private void BeginVoidMonster(PlayerData owner)
    {
        var valid = VoidMonsterSlots();
        if (valid.Count == 0) return;
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(owner, ChoiceSetVoidMonster, mask, si =>
        {
            var ok = VoidMonsterSlots();
            if (ok.Count == 0) return;
            if (!ok.Contains(si)) si = ok[0]; // es obligatorio: sin elegir, el primero
            var mgr = MonsterSlotManager.Instance;
            var all = mgr != null ? mgr.GetAllSlots() : null;
            if (all == null || si >= all.Count || all[si] == null || !all[si].HasMonster()) return;
            ReplaceMonsterInSlot(mgr, all[si]);
        });
    }

    internal void BeginVoidShop(PlayerData owner, int kind = KindVoidShop) // también The Capricious
    {
        var slots = RestockSlots();
        if (slots.Count == 0) return;
        var first = shopRevealed[slots[0]];
        System.Action<int> onPick = i =>
        {
            if (i < 0 || i >= slots.Count) i = 0; // es obligatorio
            int s = slots[i];
            if (shopRevealed != null && s < shopRevealed.Count && shopRevealed[s] != null) DiscardShopSlot(s);
        };
        _cardDecision = new CardDecision { player = owner, card = first, itemOptions = new List<KeyValuePair<PlayerData, CardData>>(), shopSlotOptions = slots, onPick = onPick, kind = kind, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, first, true);
        ShowCardDecisionLocal(owner, first, kind, null, null, _cardDecision.itemOptions, CardDecisionOptionIds);
    }
}
