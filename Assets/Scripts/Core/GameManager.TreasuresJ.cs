using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote J: Starter Deck, The Chest, The Blue Map, The Battery, Tech X, Tarot Cloth, Steamy Sale!</summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- Starter Deck

    internal bool StarterDeckReady(PlayerData p) => p != null && LootInHand(p).Count >= 8;

    /// <summary>Starter Deck: al final de tu turno, si tienes 8 cartas de Loot o más en tu mano, lootea 2.</summary>
    internal void ResolveStarterDeck(PlayerData p)
    {
        if (!StarterDeckReady(p)) return; // se vuelve a mirar al resolverse
        LootHoldingChain(p, 2);
    }

    /// <summary>Lootea N con el reparto animado (y sincronizado en red); la cadena espera a que lleguen todas las cartas
    /// (Suicide King: las penalizaciones de muerte no empiezan hasta tenerlas en la mano).</summary>
    internal void LootHoldingChain(PlayerData p, int count)
    {
        if (p == null || count <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        StartCoroutine(Busy(DealLootRoutine(new List<PlayerData> { p }, count)));
    }

    // ---------------------------------------------------------------- The Chest

    /// <summary>The Chest: si fuera a ser destruido (descartado, reroleado, pena de muerte...), en su lugar pierde sus habilidades y se convierte en un alma.</summary>
    internal bool TryChestInstead(PlayerData p, CardData item)
    {
        if (p == null || item == null || item.cardName != "The Chest" || item.cardType == CardType.Soul) return false;
        if (!p.activeItems.Contains(item) && !p.passiveItems.Contains(item))
            (item.isPassive ? p.passiveItems : p.activeItems).Add(item); // la pena de muerte ya lo había sacado de la lista
        OnPassiveItemTriggered?.Invoke(p, item);
        ConvertItemToSoul(p, item);
        OnItemStateChanged?.Invoke(p, item);
        RefreshBoardItems(p);
        OnItemsChanged?.Invoke(p);
        return true;
    }

    /// <summary>Clientes: un objeto propio que pasó a ser alma (The Chest, Pandora's Box, The Bone) también cambia en su copia.</summary>
    private void MirrorItemBecameSoul(PlayerData p, CardData soul)
    {
        if (p == null || soul == null) return;
        var item = p.activeItems.Find(c => c != null && c.cardId == soul.cardId && c.cardType != CardType.Soul)
                   ?? p.passiveItems.Find(c => c != null && c.cardId == soul.cardId && c.cardType != CardType.Soul);
        if (item == null) return;
        item.cardType = CardType.Soul;
        if (item.abilities != null) item.abilities.Clear();
        if (item.passiveModifiers != null) item.passiveModifiers.Clear();
        item.itemActivationType = ItemActivationType.Passive;
        item.counters = 0;
        item.isReady = true;
        RefreshBoardItems(p);
        OnItemsChanged?.Invoke(p);
    }

    // ---------------------------------------------------------------- The Blue Map

    /// <summary>The Blue Map: al final de tu turno, mira las 4 cartas de la cima del mazo de Tesoros y ponlas de vuelta en cualquier orden.</summary>
    internal void BeginBlueMap(PlayerData p, CardData source) => BeginDeckRearrange(p, DeckType.Treasure, source, false, 4);

    // ---------------------------------------------------------------- The Battery

    /// <summary>The Battery: hay otro objeto gastado (de cualquier jugador) que recargar.</summary>
    internal bool HasOtherRechargeableItem(CardData except)
    {
        if (players == null) return false;
        foreach (var p in players)
        {
            if (p == null || p.health <= 0 || IsRoundOneDead(p)) continue;
            foreach (var item in p.activeItems)
                if (item != null && item != except && !item.isPassive && !item.isReady && item.cardType != CardType.Soul && !item.rechargeOnlyBySelf) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- Tech X

    /// <summary>Tech X: mata al jugador o monstruo elegido (matar no es daño: no se previene).</summary>
    internal void TechXKill(PlayerData owner, TargetSelection target)
    {
        if (target == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (target.targetType == TargetType.Player && target.targetPlayer != null)
        {
            if (target.targetPlayer.health > 0) KillPlayer(target.targetPlayer);
            return;
        }
        if (target.targetType != TargetType.Monster || target.targetMonsterCard == null || MonsterSlotManager.Instance == null) return;
        foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
        {
            if (slot == null || !slot.HasMonster() || slot.GetMonsterData() != target.targetMonsterCard) continue;
            var m = slot.GetMonsterData();
            m.health = 0;
            slot.UpdateHealthDisplay();
            MonsterSlotManager.Instance.DefeatMonster(slot, owner);
            return;
        }
    }

    // ---------------------------------------------------------------- Tarot Cloth

    internal bool TarotClothCanTrigger(PlayerData owner, TriggerContext ctx) =>
        ctx != null && ctx.roller != null && ctx.roller != owner && ctx.roller.health > 0 && ctx.roller.hand != null && ctx.roller.hand.Count > 0;

    /// <summary>Tarot Cloth: quien tiró el 4 elige una carta de su mano y se la da al dueño.</summary>
    internal void ResolveTarotCloth(PlayerData owner)
    {
        var ctx = CurrentTrigger;
        if (!TarotClothCanTrigger(owner, ctx)) return;
        BeginGiveChosenLoot(owner, ctx.roller);
    }

    // ---------------------------------------------------------------- Steamy Sale!

    /// <summary>Copias de Steamy Sale! que controla 'p' (cada una divide a la mitad el precio de la tienda).</summary>
    internal static int SteamySaleCount(PlayerData p)
    {
        if (p == null) return 0;
        int n = 0;
        foreach (var c in p.passiveItems) if (c != null && !c.silenced && c.cardName == "Steamy Sale!" && c.cardType != CardType.Soul) n++;
        foreach (var c in p.activeItems) if (c != null && !c.silenced && c.cardName == "Steamy Sale!" && c.cardType != CardType.Soul) n++;
        return n;
    }
}
