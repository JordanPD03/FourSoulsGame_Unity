using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Tira un dado y ejecuta los efectos de la(s) fila(s) cuyo rango contiene el resultado (Beggar, I Am Error).</summary>
[CreateAssetMenu(fileName = "RoomRollTableEffect", menuName = "Four Souls/Effects/Room - Roll Table")]
public class RoomRollTableEffect : CardEffect
{
    [Serializable]
    public class Entry
    {
        public int min = 1;
        public int max = 6;
        public List<CardEffect> effects = new List<CardEffect>();
    }

    public int sides = 6;
    public List<Entry> entries = new List<Entry>();
    [Tooltip("Como disparador: solo entra en la cadena si hay algún objeto desactivado para recargar (AAA Battery)")]
    public bool requireRechargeableItem = false;

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (requireRechargeableItem && gameManager != null && !gameManager.HasRechargeableItem()) return false;
        return base.CanTriggerWith(gameManager, owner, ctx);
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.RollDice(sides, result =>
        {
            foreach (var e in entries)
            {
                if (e == null || result < e.min || result > e.max) continue;
                foreach (var fx in e.effects) fx?.Execute(player, card, gameManager, null);
            }
        }, player);
    }

    public override string GetDescription() => $"Tira un d{sides}";
}
