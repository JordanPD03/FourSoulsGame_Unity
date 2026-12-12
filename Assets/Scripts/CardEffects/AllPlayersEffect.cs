using System.Collections.Generic;
using UnityEngine;

/// <summary>Ejecuta una lista de efectos para CADA jugador vivo, uno tras otro (Blank Rune: "cada jugador gana/lootea/recibe...").</summary>
[CreateAssetMenu(fileName = "AllPlayersEffect", menuName = "Four Souls/Effects/All Players")]
public class AllPlayersEffect : CardEffect
{
    public List<CardEffect> effects = new List<CardEffect>();

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        foreach (var p in gameManager.GetAllPlayers())
        {
            if (p == null || p.health <= 0) continue;
            foreach (var fx in effects) fx?.Execute(p, card, gameManager, null);
        }
    }

    public override string GetDescription() => "Cada jugador: " + (effects.Count > 0 && effects[0] != null ? effects[0].GetDescription() : "");
}
