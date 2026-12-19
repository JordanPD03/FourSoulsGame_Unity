using UnityEngine;

[CreateAssetMenu(fileName = "CrystalBallEffect", menuName = "Four Souls/Effects/Crystal Ball - Predict Roll")]
public class CrystalBallEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginCrystalBall(player, card);
    }

    /// <summary>"Antes de que se tire un dado": no se puede usar en respuesta a una tirada que ya está en la cadena.</summary>
    public override bool CanPlayNow(GameManager gameManager) => gameManager == null || !gameManager.RollOnChain();

    public override string GetDescription() => "Elige un número. Si la próxima tirada es ese número, lootea 3";
}
