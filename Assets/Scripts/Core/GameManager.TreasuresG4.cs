using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote G4: Skeleton Key, Plan C, Ouija Board, Placenta, More Options, Soy Milk, Succubus, The Missing Page, The Butter Bean, The Bible.</summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- Plan C

    private int _planCSerial = -1; // turno en el que se usó Plan C (al final de ESE turno mueren todos)
    private CardData _planCCard;

    internal void BeginPlanC(PlayerData p, CardData card)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (card != null)
        {
            if (!p.activeItems.Contains(card) && !p.passiveItems.Contains(card)) return; // ya no la tiene: no se destruye, no hay efecto
            DiscardOwnedItem(p, card);
        }
        _planCSerial = _turnSerial;
        _planCCard = card;
        Debug.Log($"[Plan C] {p.playerName} lo destruye: mata a un monstruo; al final del turno mueren todos los jugadores");
        ChaosKillMonster(p);
    }

    /// <summary>Fin del turno: si se usó Plan C en este turno, entra en la cadena "mata a todos los jugadores".</summary>
    private bool FirePlanCEndOfTurn(PlayerData ending)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || _planCSerial != _turnSerial) return false;
        _planCSerial = -1;
        var link = new ChainLink
        {
            kind = ChainLinkKind.Trigger, owner = ending, card = _planCCard,
            label = "Plan C: mueren todos los jugadores"
        };
        link.resolve = () =>
        {
            foreach (var pl in PlayersInTurnOrder()) if (pl != null && pl.health > 0) KillPlayer(pl);
            return true;
        };
        PushChainLink(link);
        return true;
    }

    // ---------------------------------------------------------------- The Bible

    internal const int ChoiceSetBible = 27;
    private static readonly string[] BibleMonsterNames = { "Mom!", "Mom's Heart!", "It Lives!" };

    private List<int> BibleMonsterSlots()
    {
        var list = new List<int>();
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (all == null) return list;
        foreach (var si in KillableMonsterSlots())
        {
            if (si < 0 || si >= all.Count || all[si] == null || !all[si].HasMonster()) continue;
            var m = all[si].GetMonsterData();
            if (m != null && System.Array.IndexOf(BibleMonsterNames, m.cardName) >= 0) list.Add(si);
        }
        return list;
    }

    private bool IsAttacking(PlayerData p)
    {
        if (p == null) return false;
        if (isInCombat) return combatPlayer == p;
        if (pvpInProgress) { var cur = GetCurrentPlayer(); return cur != null && cur.playerId == p.playerId; }
        return false;
    }

    /// <summary>bit 0 = hay una maldición; bit 1 = 'owner' está atacando; bit 2 = hay un Mom!/Mom's Heart!/It Lives! que matar.</summary>
    internal int BibleOptionsMask(PlayerData owner)
    {
        int mask = 0;
        if (players != null) foreach (var p in players) if (p != null && CursesOf(p).Count > 0) { mask |= 1; break; }
        if (IsAttacking(owner)) mask |= 2;
        if (BibleMonsterSlots().Count > 0) mask |= 4;
        return mask;
    }

    internal void BeginBible(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        int mask = BibleOptionsMask(p);
        if (mask == 0) return;
        BeginChoice(p, ChoiceSetBible, mask, idx =>
        {
            ApplyBibleOption(p, idx);
        });
    }

    internal void ApplyBibleOption(PlayerData p, int idx)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (idx < 0 || (BibleOptionsMask(p) & (1 << idx)) == 0) { Debug.Log("[The Bible] Esa opción ya no se puede hacer"); return; }
        switch (idx)
        {
            case 0: BeginDestroyCurse(p); break;
            case 1: Debug.Log($"[The Bible] {p.playerName} cancela su ataque"); CancelWholeAttack(grantExtraAttack: false); break;
            case 2: BibleKillMonster(p); break;
        }
    }

    private void BibleKillMonster(PlayerData p)
    {
        var valid = BibleMonsterSlots();
        if (valid.Count == 0) return;
        System.Action<int> kill = si =>
        {
            if (!BibleMonsterSlots().Contains(si)) return;
            var all = MonsterSlotManager.Instance.GetAllSlots();
            var m = all[si].GetMonsterData();
            if (m != null) { m.health = 0; all[si].UpdateHealthDisplay(); }
            MonsterSlotManager.Instance.DefeatMonster(all[si], p); // matar no es daño: no se previene
        };
        if (valid.Count == 1) { kill(valid[0]); return; }
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(p, ChoiceSetMonsterKill, mask, si => { if (si >= 0) kill(si); });
    }

    // ---------------------------------------------------------------- Ouija Board / More Options

    internal int DeckCount(DeckType d) => GetDeck(d).Count;

    internal void BeginSpecialDeckPeek(PlayerData owner, CardData card, DeckType deck, int count, int mode)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        BeginDeckRearrange(owner, deck, card, pickOne: mode == 1, count: count);
        if (_deckRearrange != null && _deckRearrange.player == owner) _deckRearrange.mode = mode;
    }

    /// <summary>Ouija Board: order[0] = carta elegida. Si es un Evento se puede poner en un espacio no atacado; todo lo demás va al fondo al azar.</summary>
    private void ApplyOuija(DeckRearrangeSession s, int[] order)
    {
        var peeked = s.peeked;
        var deck = GetDeck(DeckType.Monster); // cima = índice 0
        if (peeked == null || peeked.Count == 0 || deck.Count < peeked.Count) return;
        CardData chosen = null;
        if (order != null && order.Length > 0 && order[0] >= 0 && order[0] < peeked.Count) chosen = peeked[order[0]];
        deck.RemoveRange(0, peeked.Count);
        var rest = new List<CardData>();
        foreach (var c in peeked) if (c != chosen) rest.Add(c);
        bool canPlace = chosen != null && chosen.monsterKind == MonsterKind.Event && D10Slots().Count > 0;
        if (!canPlace && chosen != null) rest.Add(chosen); // no era un Evento (o no hay espacio): también al fondo
        for (int i = rest.Count - 1; i > 0; i--) { int j = Random.Range(0, i + 1); var t = rest[i]; rest[i] = rest[j]; rest[j] = t; } // orden al azar
        deck.AddRange(rest);
        Debug.Log($"[Ouija Board] {rest.Count} cartas al fondo del mazo de monstruos{(canPlace ? $"; {chosen.cardName} se puede poner en un espacio" : "")}");
        if (!canPlace) return;
        var owner = s.player;
        int mask = 0;
        foreach (var v in D10Slots()) mask |= 1 << v;
        BeginChoice(owner, ChoiceSetD10, mask, si =>
        {
            var mgr = MonsterSlotManager.Instance;
            var all = mgr != null ? mgr.GetAllSlots() : null;
            if (si < 0 || !D10Slots().Contains(si) || all == null || si >= all.Count || all[si] == null)
            {
                GetDeck(DeckType.Monster).Add(chosen); // "puedes": no lo puso → al fondo con el resto
                return;
            }
            mgr.PlaceOverlayMonster(all[si], chosen);
            ResolvePlacedSpecial(all[si], chosen, GetCurrentPlayer() ?? owner, true, false); // el evento hace su efecto
        });
    }

    // ---------------------------------------------------------------- Soy Milk / Mom's Knife

    /// <summary>"Causa 1 de daño a cada otro monstruo" al causar daño de combate: Soy Milk (siempre) y Mom's Knife (con un 6).</summary>
    private int OtherMonstersSplashCount(PlayerData attacker, int attackRoll, out CardData source)
    {
        source = null;
        int n = 0;
        foreach (var c in OwnedItems(attacker))
        {
            if (c == null) continue;
            if (c.silenced) continue;
            if (c.cardName == "Soy Milk" || (c.cardName == "Mom's Knife" && attackRoll == 6)) { n++; if (source == null) source = c; }
        }
        return n;
    }
}
