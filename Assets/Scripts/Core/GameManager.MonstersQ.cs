using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Monstruos del lote Q: Boss Rush!, Blastocyst, Angel Room, Brain, Curse of Blood Lust y Bony.</summary>
public partial class GameManager
{
    internal const int ChoiceSetBossRush = 39; // Boss Rush!: espacio de monstruos para el jefe revelado

    private int _bossRushActive; // >0 mientras Boss Rush! revela cartas (el evento no sale de su espacio hasta terminar)

    /// <summary>Servidor → clientes: carta revelada boca arriba sobre el mazo de monstruos (-1 = se quita).</summary>
    public event Action<int> OnMonsterDeckReveal;
    private GameObject _deckRevealObj;

    internal static bool IsBossCard(CardData c) =>
        c != null && c.monsterKind == MonsterKind.Normal && (c.cardType == CardType.Boss || c.rewardSoulsMin > 0 || c.rewardSoulsMax > 0);

    // ---------------------------------------------------------------- Boss Rush!

    internal void BeginBossRush(PlayerData active, CardData eventCard)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || active == null) return;
        StartCoroutine(BossRushRoutine(active, eventCard));
    }

    /// <summary>Espacios donde puede ir un jefe: no la habitación, no el atacado, no el del propio evento.</summary>
    private int BossRushSlotMask(CardData eventCard)
    {
        int mask = 0;
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (all == null) return 0;
        for (int i = 0; i < all.Count && i < 16; i++)
        {
            var s = all[i];
            if (s == null || s.IsSpecialSlot) continue;
            if (isInCombat && s == combatSlot) continue; // "que no estén siendo atacados"
            if (eventCard != null && s.HasMonster() && s.CurrentMonster == eventCard) continue;
            if (s.HasMonster() && IsMonsterDying(s.GetMonsterData())) continue;
            mask |= 1 << i;
        }
        return mask;
    }

    private IEnumerator BossRushRoutine(PlayerData active, CardData eventCard)
    {
        _bossRushActive++;
        var placed = new List<CardData>();
        try
        {
            int guard = 0;
            while (placed.Count < 2 && guard++ < 300)
            {
                var c = DrawRawMonster();
                if (c == null) break; // no quedan cartas
                ShowDeckReveal(c);
                OnMonsterDeckReveal?.Invoke(c.cardId);
                yield return new WaitForSeconds(1.0f); // se ve la carta dada vuelta sobre el mazo
                var deckPos = CardDealFx.DeckWorldPosition(DeckType.Monster);
                if (!IsBossCard(c))
                {
                    HideDeckReveal(); OnMonsterDeckReveal?.Invoke(-1);
                    LogGame($"{LogCard(c)} va al descarte ({LogCardName("Boss Rush!")})");
                    DiscardMonster(c, deckPos);
                    yield return new WaitForSeconds(0.55f);
                    continue;
                }
                int mask = BossRushSlotMask(eventCard);
                if (mask == 0)
                {
                    HideDeckReveal(); OnMonsterDeckReveal?.Invoke(-1);
                    DiscardMonster(c, deckPos); // no hay espacio posible
                    yield return new WaitForSeconds(0.55f);
                    continue;
                }
                int picked = -2;
                int single = -1, bits = 0;
                for (int i = 0; i < 16; i++) if ((mask & (1 << i)) != 0) { bits++; single = i; }
                if (bits == 1) picked = single;
                else BeginChoice(active, ChoiceSetBossRush, mask, i => picked = i);
                while (picked == -2) yield return null;
                if (picked < 0 || (mask & (1 << picked)) == 0) picked = single; // sin elegir: el último posible
                var all = MonsterSlotManager.Instance.GetAllSlots();
                var slot = picked >= 0 && picked < all.Count ? all[picked] : null;
                HideDeckReveal(); OnMonsterDeckReveal?.Invoke(-1);
                if (slot == null) { DiscardMonster(c, deckPos); continue; }
                if (slot.HasMonster()) MonsterSlotManager.Instance.PlaceOverlayMonster(slot, c);
                else { MonsterSlotManager.Instance.SetMonsterDirect(slot, c); NotifyMonsterSlotContentChanged(slot); }
                placed.Add(c);
                LogGame($"{LogName(active)} pone {LogCard(c)} en un espacio de monstruos ({LogCardName("Boss Rush!")})");
                yield return new WaitForSeconds(0.7f);
            }
            if (placed.Count > 0 && active.health > 0 && active == GetCurrentPlayer())
            {
                GrantExtraAttack(active, 1, false, true); // debe atacar una vez adicional...
                SetForcedAttack(placed[0], placed.Count > 1 ? placed[1] : null); // ...a uno de ellos
                LogGame($"{LogName(active)} debe atacar una vez adicional a uno de ellos ({LogCardName("Boss Rush!")})");
            }
        }
        finally
        {
            HideDeckReveal();
            _bossRushActive = Mathf.Max(0, _bossRushActive - 1);
        }
    }

    private void ShowDeckReveal(CardData c)
    {
        HideDeckReveal();
        if (c == null) return;
        Sprite front = c.frontSprite != null ? c.frontSprite : (!string.IsNullOrEmpty(c.frontSpritePath) ? Resources.Load<Sprite>(c.frontSpritePath) : null);
        _deckRevealObj = CardDealFx.RevealOnDeck(DeckType.Monster, front);
        GameAudioHooks.PlayMonsterRevealed(c);
    }

    private void HideDeckReveal()
    {
        if (_deckRevealObj != null) Destroy(_deckRevealObj);
        _deckRevealObj = null;
    }

    internal void Network_MirrorMonsterDeckReveal(CardData c)
    {
        if (c == null) HideDeckReveal(); else ShowDeckReveal(c);
    }

    // ---------------------------------------------------------------- Curse of Blood Lust

    /// <summary>Curse of Blood Lust: al empezar su turno, debe atacar si es capaz (si nada más ya lo obliga).</summary>
    private void ApplyCurseAttackDuty(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || p.health <= 0) return;
        bool cursed = false;
        foreach (var c in p.passiveItems) if (c != null && c.curseMustAttack) cursed = true;
        foreach (var c in p.activeItems) if (c != null && c.curseMustAttack) cursed = true;
        if (!cursed || p.mustAttackAny > 0 || p.mustAttackDeck > 0) return; // un solo ataque cumple todas las obligaciones
        p.mustAttackAny++;
        OnPlayerLootStateChanged?.Invoke(p);
        RefreshExtraAttackBadge(p);
    }
}
