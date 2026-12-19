using UnityEngine;

/// <summary>Diplopia: elige un objeto pasivo no eterno; esto se convierte en una copia suya hasta el final del turno.</summary>
[CreateAssetMenu(fileName = "DiplopiaEffect", menuName = "Four Souls/Effects/Diplopia - Copy Passive Item")]
public class DiplopiaEffect : CardEffect
{
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner) => gameManager != null && gameManager.HasDiplopiaTarget(null);

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDiplopia(player, card);
    }

    public override string GetDescription() => "Copia un objeto pasivo no eterno hasta el final del turno";
}
