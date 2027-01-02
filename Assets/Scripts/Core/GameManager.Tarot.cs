using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cartas de Tarot (Loot V–XXI): lógica de servidor de los efectos que no encajan en los efectos genéricos.
/// Todo corre en el servidor (u offline); los clientes reciben el resultado por los mirrors habituales.
/// </summary>
public partial class GameManager
{
    // ---- Tipos de selección (CardDecision.kind) que usan estas cartas
    internal const int KindViewHand = 19;      // The World: ver la mano de un jugador (opciones = sus cartas; prefijo = índice del dueño)
    internal const int KindJudgementPlayer = 20; // Judgement: elegir al jugador con más almas
    internal const int KindPickSoul = 21;      // Judgement: elegir el alma que se destruye
    internal const int KindDevilDestroy = 22;  // The Devil: objeto propio a destruir (en el tablero)
    internal const int KindDevilSteal = 23;    // The Devil: objeto de otro jugador a robar (en el tablero)
    internal const int KindDevilShop = 24;     // The Devil: objeto de la tienda a robar (panel)

    internal const int ChoiceSetTemperance = 6, ChoiceSetDevilSource = 7;

    /// <summary>Servidor: un alma se destruyó (Judgement). Los clientes la quitan de su copia.</summary>
    public event Action<PlayerData, CardData> OnSoulLost;

    // ---------------------------------------------------------------- Penalizaciones de muerte (aviso)

    /// <summary>Servidor: 'player' empezó (true) o terminó (false) de pagar sus penalizaciones de muerte.</summary>
    public event Action<PlayerData, bool> OnDeathPenaltyStatus;
    private bool _deathStatusShown;

    /// <summary>Los demás jugadores ven un aviso mientras alguien paga sus penalizaciones (útil si mueren varios a la vez).</summary>
    internal void ShowDeathPenaltyStatusLocal(PlayerData player, bool active)
    {
        if (player == null || turnAnnouncerUI == null) return;
        if (active)
        {
            if (IsLocalPlayer(player)) return; // el que paga ya ve sus propias indicaciones
            turnAnnouncerUI.ShowPersistentMessage($"{player.playerName} está pagando sus penalidades...");
            _deathStatusShown = true;
        }
        else if (_deathStatusShown)
        {
            _deathStatusShown = false;
            turnAnnouncerUI.HideMessage();
        }
    }

    // ---------------------------------------------------------------- The Lovers / The Chariot / Strength

    /// <summary>Hasta el final del turno: +ataque, +vida máxima (cura lo ganado) y ataques adicionales.</summary>
    internal void ApplyTarotBuff(PlayerData target, int attack, int health, int extraAttacks)
    {
        if (target == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (attack != 0) ApplyTemporaryAttackBuff(new TargetSelection { targetType = TargetType.Player, targetPlayer = target }, attack);
        if (health != 0)
        {
            target.tempHealthBonus += health;
            ReconcilePassiveMaxHealth(); // sube la vida máxima y cura lo ganado (si está vivo)
            OnPlayerLootStateChanged?.Invoke(target); // los clientes copian el bonus (y lo quitan al final del turno)
        }
        if (extraAttacks > 0) GrantExtraAttack(target, extraAttacks);
    }

    // ---------------------------------------------------------------- Justice

    /// <summary>'player' lootea y gana ¢ hasta tener tantas cartas en la mano y ¢ como 'target'.</summary>
    internal void ApplyJustice(PlayerData player, PlayerData target)
    {
        if (player == null || target == null || player == target || NetworkPrototypeHelper.IsRemoteClient) return;
        int loot = (target.hand != null ? target.hand.Count : 0) - (player.hand != null ? player.hand.Count : 0);
        int coins = target.coins - player.coins;
        if (loot > 0) GiveLootCards(player, loot);
        if (coins > 0) ChangePlayerCoins(player, coins);
    }

    // ---------------------------------------------------------------- Death

    /// <summary>Mata a 'target' (no es daño: no se puede prevenir, pero Broken Ankh sí reacciona a "cuando fueras a morir").</summary>
    internal void KillPlayer(PlayerData target)
    {
        if (target == null || target.health <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        _noDamageReplacement++;
        try { ChangePlayerHealth(target, -target.health, preventable: false, countsAsDamage: false); }
        finally { _noDamageReplacement = Mathf.Max(0, _noDamageReplacement - 1); }
    }

    // ---------------------------------------------------------------- The Tower

    internal void DamageAllMonsters(int amount)
    {
        if (amount <= 0 || NetworkPrototypeHelper.IsRemoteClient || MonsterSlotManager.Instance == null) return;
        var slots = new List<MonsterSlot>(MonsterSlotManager.Instance.GetAllSlots());
        foreach (var slot in slots)
        {
            if (slot == null || !slot.HasMonster()) continue;
            var m = slot.GetMonsterData();
            if (m == null || !IsMonsterLike(m)) continue; // también Gus (habitación atacable)
            MonsterSlotManager.Instance.DamageMonster(slot, amount);
        }
    }

    // ---------------------------------------------------------------- The Sun

    /// <summary>The Sun: la carta (ya en el descarte de Loot) va al fondo del mazo de Loot; si lo hace y es tu turno, tienes un turno extra.</summary>
    internal void SunToBottomAndExtraTurn(PlayerData player, CardData card)
    {
        if (player == null || card == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var pile = GetDiscardPile(CardType.Loot);
        int i = pile.LastIndexOf(card);
        if (i < 0) i = pile.FindLastIndex(c => c != null && c.cardId == card.cardId);
        if (i < 0) return; // ya no está en el descarte: no se pudo poner en el fondo
        var c0 = pile[i];
        pile.RemoveAt(i);
        lootDeck.Add(c0); // Loot: la cima es el índice 0, el fondo el final
        OnPileMoved?.Invoke(1, (int)CardType.Loot, c0.cardId);
        StartCoroutine(Busy(PileMoveVisualRoutine(1, c0)));
        if (GetCurrentPlayer() == player)
        {
            player.extraTurns++;
            OnPlayerLootStateChanged?.Invoke(player); // icono de sol en la barra de bufos (también en los clientes)
        }
    }

    /// <summary>Índice del siguiente turno, teniendo en cuenta los turnos extra (The Sun).</summary>
    private int NextTurnIndex()
    {
        var cur = currentPlayerIndex >= 0 && currentPlayerIndex < players.Count ? players[currentPlayerIndex] : null;
        if (cur != null && cur.extraTurns > 0)
        {
            cur.extraTurns--;
            OnPlayerLootStateChanged?.Invoke(cur);
            return currentPlayerIndex;
        }
        int next = (currentPlayerIndex + 1) % players.Count;
        // Famine: quien deba saltarse su turno lo pierde (y pasa al siguiente)
        for (int guard = 0; guard < players.Count; guard++)
        {
            var np = players[next];
            if (np == null || np.skipTurns <= 0) break;
            np.skipTurns--;
            OnPlayerLootStateChanged?.Invoke(np);
            ShowLocalHint($"{np.playerName} salta su turno");
            next = (next + 1) % players.Count;
        }
        return next;
    }

    // ---------------------------------------------------------------- Temperance

    internal void BeginTemperance(PlayerData player, CardData card)
    {
        if (player == null || NetworkPrototypeHelper.IsRemoteClient) return;
        BeginChoice(player, ChoiceSetTemperance, 0, idx =>
        {
            if (idx < 0) idx = 0; // sin respuesta: la opción menor
            int dmg = idx == 1 ? 2 : 1, coins = idx == 1 ? 8 : 4;
            var link = new ChainLink
            {
                kind = ChainLinkKind.Trigger, owner = player, card = card,
                label = $"{(card != null ? card.cardName : "Temperance")}: recibe {dmg} de daño y gana {coins}¢"
            };
            link.resolve = () =>
            {
                ChangePlayerHealth(player, -dmg);
                ChangePlayerCoins(player, coins);
                return true;
            };
            PushChainLink(link);
        });
    }

    // ---------------------------------------------------------------- The World

    /// <summary>The World: mira la mano de cada jugador (una por una), luego ejecuta 'then' (lootea 2).</summary>
    internal void BeginViewAllHands(PlayerData viewer, Action then)
    {
        if (viewer == null || NetworkPrototypeHelper.IsRemoteClient) { then?.Invoke(); return; }
        var queue = new List<PlayerData>();
        foreach (var p in PlayersInTurnOrder()) if (p != null && p != viewer && p.hand != null && p.hand.Count > 0) queue.Add(p);
        ViewNextHand(viewer, queue, 0, then);
    }

    private void ViewNextHand(PlayerData viewer, List<PlayerData> queue, int i, Action then, int srcFlag = 0)
    {
        if (i >= queue.Count) { then?.Invoke(); return; }
        var owner = queue[i];
        var cards = new List<CardData>(owner.hand);
        if (cards.Count == 0) { ViewNextHand(viewer, queue, i + 1, then, srcFlag); return; }
        int ownerCode = players.IndexOf(owner) + srcFlag; // srcFlag 100: Mom's Eye (solo cambia el título)
        _cardDecision = new CardDecision { player = viewer, card = cards[0], options = cards, onPick = _ => ViewNextHand(viewer, queue, i + 1, then, srcFlag), kind = KindViewHand, swapTheirCount = ownerCode, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(viewer, cards[0], true);
        ShowCardDecisionLocal(viewer, cards[0], KindViewHand, cards, null, null, new[] { ownerCode });
    }

    // ---------------------------------------------------------------- The Hanged Man

    /// <summary>Mira la cima de cada mazo; puede poner cada una en el fondo. Luego 'then' (lootea 2).</summary>
    internal void BeginHangedMan(PlayerData player, Action then)
    {
        if (player == null || NetworkPrototypeHelper.IsRemoteClient) { then?.Invoke(); return; }
        int mask = 0;
        for (int i = 0; i < HangedDecks.Length; i++) if (PeekTopCard(HangedDecks[i]) != null) mask |= 1 << i;
        HangedManStep(player, mask, then);
    }

    private static readonly DeckType[] HangedDecks = { DeckType.Loot, DeckType.Treasure, DeckType.Monster, DeckType.Room };

    /// <summary>El jugador elige en el tablero uno de los mazos que aún no miró (máscara 'remaining'); clic derecho termina.</summary>
    private void HangedManStep(PlayerData player, int remaining, Action then)
    {
        if (remaining == 0) { then?.Invoke(); return; }
        BeginChoice(player, ChoiceSetHangedDeck, remaining, idx =>
        {
            if (idx < 0 || idx >= HangedDecks.Length || (remaining & (1 << idx)) == 0) { then?.Invoke(); return; }
            int rest = remaining & ~(1 << idx);
            var d = HangedDecks[idx];
            var top = PeekTopCard(d);
            if (top == null) { HangedManStep(player, rest, then); return; }
            BeginCardDecision(player, top, toBottom =>
            {
                if (toBottom) MoveTopCardToBottom(d);
                HangedManStep(player, rest, then);
            });
        });
    }

    // ---------------------------------------------------------------- Judgement

    internal void BeginJudgement(PlayerData chooser)
    {
        if (chooser == null || NetworkPrototypeHelper.IsRemoteClient) return;
        int max = 0;
        foreach (var p in players) if (p != null && p.souls > max) max = p.souls;
        if (max <= 0) return; // nadie tiene almas
        var top = new List<PlayerData>();
        foreach (var p in players) if (p != null && p.souls == max) top.Add(p);
        if (top.Count == 1) { BeginDestroyOwnSoul(top[0]); return; }
        BeginPlayerPick(chooser, top, i =>
        {
            var who = i >= 0 && i < top.Count ? top[i] : top[UnityEngine.Random.Range(0, top.Count)];
            BeginDestroyOwnSoul(who);
        }, KindJudgementPlayer);
    }

    /// <summary>'owner' destruye un alma que controla (elige cuál si tiene varias distintas).</summary>
    private void BeginDestroyOwnSoul(PlayerData owner)
    {
        if (owner == null || owner.souls <= 0) return;
        var options = new List<CardData>();
        foreach (var c in owner.soulCards) if (c != null) options.Add(c);
        if (options.Count <= 1) { DestroySoul(owner, options.Count == 1 ? options[0] : null); return; }
        BeginCardPick(owner, options, i =>
        {
            var c = i >= 0 && i < options.Count ? options[i] : options[UnityEngine.Random.Range(0, options.Count)];
            DestroySoul(owner, c);
        }, KindPickSoul);
    }

    private void DestroySoul(PlayerData owner, CardData soul)
    {
        if (owner == null || owner.souls <= 0) return;
        ApplySoulLoss(owner, soul);
        OnSoulLost?.Invoke(owner, soul);
    }

    /// <summary>Servidor y clientes: quita el alma (y su carta, si la tiene) del jugador.</summary>
    private void ApplySoulLoss(PlayerData owner, CardData soul)
    {
        owner.souls = Mathf.Max(0, owner.souls - 1);
        if (soul != null && ConsumeExtraSoul(owner, soul)) return; // Mom!: le quedan almas, la carta se queda
        if (soul != null)
        {
            int i = owner.soulCards.IndexOf(soul);
            if (i < 0) i = owner.soulCards.FindIndex(c => c != null && c.cardId == soul.cardId);
            CardData removed = null;
            if (i >= 0) { removed = owner.soulCards[i]; owner.soulCards.RemoveAt(i); }
            // Un objeto convertido en alma (The Bone) también deja el tablero
            var item = owner.activeItems.Find(c => c != null && c.cardId == soul.cardId && c.cardType == CardType.Soul)
                       ?? owner.passiveItems.Find(c => c != null && c.cardId == soul.cardId && c.cardType == CardType.Soul);
            if (item != null)
            {
                if (!owner.activeItems.Remove(item)) owner.passiveItems.Remove(item);
                RefreshBoardItems(owner);
                OnItemsChanged?.Invoke(owner);
            }
            // Un monstruo destruido como alma va a su descarte
            var card = removed ?? soul;
            if (card.cardType == CardType.Monster || card.cardType == CardType.Boss)
            {
                GetDiscardPile(card.cardType).Add(card);
                RefreshDiscardPileTop(card.cardType);
            }
        }
    }

    internal void Network_MirrorSoulLost(PlayerData owner, CardData soul)
    {
        if (owner == null) return;
        ApplySoulLoss(owner, soul);
        OnSoulLost?.Invoke(owner, soul);
    }

    // ---------------------------------------------------------------- The Devil

    /// <summary>The Devil: destruye un objeto (no eterno) que controles; si lo haces, roba un objeto no eterno de un jugador o de la tienda.</summary>
    internal void BeginDevilTarot(PlayerData player)
    {
        if (player == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var own = GetDonatableItems(player, null).FindAll(c => !c.hiddenCurse); // Baby Haunt no se puede destruir
        if (own.Count == 0) return; // nada que destruir: no pasa nada
        var ownOptions = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var o in own) ownOptions.Add(new KeyValuePair<PlayerData, CardData>(player, o));
        BeginItemPick(player, ownOptions, idx =>
        {
            if (idx < 0 || idx >= own.Count) return; // no eligió: no destruye, no roba
            var item = own[idx];
            if (!player.activeItems.Contains(item) && !player.passiveItems.Contains(item)) return;
            DiscardOwnedItem(player, item);
            BeginDevilSteal(player);
        }, KindDevilDestroy);
    }

    /// <summary>¿'player' tiene un objeto que pueda destruir (no eterno, no alma)? Sin uno, The Devil no se puede jugar.</summary>
    internal bool HasDestroyableItem(PlayerData player) => player != null && GetDonatableItems(player, null).Exists(c => !c.hiddenCurse);

    /// <summary>Roba: una sola selección EN EL TABLERO con los objetos no eternos de los demás jugadores y los de la tienda.</summary>
    private void BeginDevilSteal(PlayerData player)
    {
        var fromPlayers = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var p in players)
        {
            if (p == null || p == player) continue;
            foreach (var it in GetDonatableItems(p, null)) fromPlayers.Add(new KeyValuePair<PlayerData, CardData>(p, it));
        }
        var shopSlots = new List<int>();
        for (int s = 0; s < shopRevealed.Count; s++) if (shopRevealed[s] != null && !shopRevealed[s].isEternal && !shopRevealed[s].hiddenCurse) shopSlots.Add(s);
        int total = fromPlayers.Count + shopSlots.Count;
        if (total == 0) return;
        var first = fromPlayers.Count > 0 ? fromPlayers[0].Value : shopRevealed[shopSlots[0]];
        Action<int> onPick = idx =>
        {
            if (idx < 0 || idx >= total) idx = UnityEngine.Random.Range(0, total); // robar es obligatorio
            if (idx < fromPlayers.Count)
            {
                var kv = fromPlayers[idx];
                if (!kv.Key.activeItems.Contains(kv.Value) && !kv.Key.passiveItems.Contains(kv.Value)) return;
                TransferItem(kv.Key, player, kv.Value);
            }
            else GainShopItemFree(player, shopSlots[idx - fromPlayers.Count]);
        };
        _cardDecision = new CardDecision { player = player, card = first, itemOptions = fromPlayers, shopSlotOptions = shopSlots, onPick = onPick, kind = KindDevilSteal, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(player, first, true);
        ShowCardDecisionLocal(player, first, KindDevilSteal, null, null, fromPlayers, CardDecisionOptionIds);
    }

    /// <summary>Opciones de tienda codificadas para la red junto a las de objetos: -(slot + 2) (los objetos son códigos >= 0).</summary>
    internal static int EncodeShopOption(int slot) => -(slot + 2);
    internal static List<int> DecodeShopOptions(int[] raw)
    {
        var list = new List<int>();
        if (raw != null) foreach (var v in raw) if (v <= -2) list.Add(-v - 2);
        return list;
    }

    /// <summary>Gana el objeto de la tienda en 'slotIndex' sin pagar (como una compra, con el mismo vuelo y la reposición).</summary>
    private void GainShopItemFree(PlayerData player, int slotIndex)
    {
        if (player == null || slotIndex < 0 || slotIndex >= shopRevealed.Count) return;
        var card = shopRevealed[slotIndex];
        if (card == null || card.hiddenCurse) return;
        (card.isPassive ? player.passiveItems : player.activeItems).Add(card);
        OnCardPlayed?.Invoke(player, card);
        OnTreasurePurchased?.Invoke(player, card, slotIndex);
        AddBonusSoulCounter(BonusSoulCondition.TreasureCounters); // Soul of Pride
        shopRevealed[slotIndex] = DrawTopTreasure();
        OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));
    }
}
