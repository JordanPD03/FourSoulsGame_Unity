using System.Collections.Generic;
using UnityEngine;

/// <summary>Eternos del lote R: Lemegeton (The Zealot), Keeper's Bargain (The Miser), IBS (The Soiled), Berserk (The Savage).
/// Bag of Crafting (The Hoarder) solo usa costos y efectos que ya existían.</summary>
public partial class GameManager
{
    internal const int KindKeepersBargain = 98;   // Keeper's Bargain: ¿ganar 1¢? (cada otro jugador)
    internal const int KindLemegetonDestroy = 99; // Lemegeton: objeto no eterno propio a destruir al final del turno (en el tablero)

    private static bool IsNamedItem(CardData c, string name) => c != null && !c.silenced && c.cardType != CardType.Soul && c.cardName == name;

    private static int CountNamedItems(PlayerData p, string name)
    {
        if (p == null) return 0;
        int n = 0;
        foreach (var c in p.passiveItems) if (IsNamedItem(c, name)) n++;
        foreach (var c in p.activeItems) if (IsNamedItem(c, name)) n++;
        return n;
    }

    // ---------------------------------------------------------------- Lemegeton

    /// <summary>Gana +1 tesoro y deja marcado el "destruye un objeto" del final del turno (varias activaciones en el mismo turno = una sola destrucción).</summary>
    internal void ActivateLemegeton(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        p.lemegetonDestroyPending = true;
        LogGame($"{LogName(p)} usa {LogCardName("Lemegeton")}: gana +1 tesoro (al final de su turno destruirá un objeto)");
        GrantTreasureToPlayer(p);
    }

    /// <summary>Fin del turno de 'ending': si usó Lemegeton, destruye UN objeto no eterno que controle (obligatorio; lo elige él).</summary>
    private bool PushLemegetonEnd(PlayerData ending)
    {
        if (ending == null || !ending.lemegetonDestroyPending) return false;
        ending.lemegetonDestroyPending = false;
        if (!GetDonatableItems(ending, null).Exists(c => !c.hiddenCurse)) return false; // nada que destruir
        PushChainLink(new ChainLink
        {
            kind = ChainLinkKind.Trigger, owner = ending, label = "Lemegeton: destruye un objeto no eterno que controles",
            resolve = () => { BeginLemegetonDestroy(ending); return true; }
        });
        return true;
    }

    private void BeginLemegetonDestroy(PlayerData p)
    {
        var own = GetDonatableItems(p, null).FindAll(c => !c.hiddenCurse);
        if (own.Count == 0) return;
        System.Action<CardData> destroy = item =>
        {
            if (item == null || (!p.activeItems.Contains(item) && !p.passiveItems.Contains(item))) return;
            LogGame($"{LogName(p)} destruye {LogCard(item)} (Lemegeton)");
            DiscardOwnedItem(p, item);
        };
        if (own.Count == 1) { destroy(own[0]); return; }
        var options = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var o in own) options.Add(new KeyValuePair<PlayerData, CardData>(p, o));
        BeginItemPick(p, options, idx =>
        {
            if (idx < 0 || idx >= own.Count) idx = Random.Range(0, own.Count); // es obligatorio
            destroy(own[idx]);
        }, KindLemegetonDestroy);
    }

    // ---------------------------------------------------------------- Keeper's Bargain

    /// <summary>Cada otro jugador (en orden de turno) elige si gana 1¢; luego quien lo activó gana 1¢ + 1¢ por cada uno que aceptó.</summary>
    internal void ActivateKeepersBargain(PlayerData p, CardData card)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var others = new List<PlayerData>();
        int start = players.IndexOf(p);
        for (int k = 1; k < players.Count; k++)
        {
            var o = players[(start + k) % players.Count];
            if (o != null && o != p) others.Add(o);
        }
        int accepted = 0;
        System.Action<int> ask = null;
        ask = i =>
        {
            if (i >= others.Count)
            {
                int gain = 1 + accepted;
                LogGame($"{LogName(p)} gana {gain}¢ ({LogCardName("Keeper's Bargain")}: {accepted} jugador(es) aceptaron 1¢)");
                ChangePlayerCoins(p, gain);
                return;
            }
            var o = others[i];
            BeginCardDecision(o, card, yes =>
            {
                if (yes)
                {
                    accepted++;
                    LogGame($"{LogName(o)} acepta ganar 1¢ ({LogCardName("Keeper's Bargain")})");
                    ChangePlayerCoins(o, 1);
                }
                ask(i + 1);
            }, KindKeepersBargain);
        };
        ask(0);
    }

    /// <summary>Keeper's Bargain: "los objetos de tienda que compres cuestan 3¢ menos" (antes de los descuentos a la mitad).</summary>
    internal int KeepersBargainDiscount(PlayerData buyer) => 3 * CountNamedItems(buyer, "Keeper's Bargain");

    // ---------------------------------------------------------------- IBS

    // IsAttackingMonster(p) ya existe (Cursed Eye, GameManager.TreasuresN.cs)

    internal void IbsCancelMonsterAttack(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (!IsAttackingMonster(p)) { Debug.Log("[IBS] Ya no hay un ataque tuyo sobre un monstruo que cancelar"); return; }
        LogGame($"{LogName(p)} cancela su ataque ({LogCardName("IBS")})");
        CancelWholeAttack(grantExtraAttack: false);
    }

    // ---------------------------------------------------------------- Berserk

    /// <summary>Berserk: cada vez que su dueño mata a un monstruo, +1♥ hasta el final del turno (entra en la cadena).</summary>
    private void FireBerserkKill(PlayerData killer)
    {
        if (killer == null || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var it in OwnedItemsSnapshot(killer))
        {
            if (!IsNamedItem(it, "Berserk")) continue;
            var item = it;
            PushChainLink(new ChainLink
            {
                kind = ChainLinkKind.Trigger, owner = killer, card = item, label = "Berserk: +1♥ hasta el final del turno",
                resolve = () =>
                {
                    LogGame($"{LogName(killer)} gana +1♥ hasta el final del turno ({LogCard(item)})");
                    ApplyTarotBuff(killer, 0, 1, 0);
                    return true;
                }
            });
        }
    }
}
