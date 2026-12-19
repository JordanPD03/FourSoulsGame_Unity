using UnityEngine;

/// <summary>Judgement: elige al jugador con más almas (o uno de los empatados); ese jugador destruye un alma que controle.</summary>
[CreateAssetMenu(fileName = "JudgementEffect", menuName = "Four Souls/Effects/Tarot - Judgement")]
public class JudgementEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        gameManager.BeginJudgement(player);
    }

    /// <summary>Sin almas en juego no hay nada que destruir: la carta no se puede jugar.</summary>
    public override bool CanPlayNow(GameManager gameManager)
    {
        if (gameManager == null) return false;
        foreach (var p in gameManager.GetAllPlayers()) if (p != null && p.souls > 0) return true;
        return false;
    }

    public override string GetDescription() => "El jugador con más almas destruye un alma";
}
