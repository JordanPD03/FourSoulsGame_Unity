using UnityEngine;

/// <summary>Flush!: elige uno: monstruos no atacados al fondo del mazo de Monstruos, o la tienda al fondo del mazo de Tesoros.</summary>
[CreateAssetMenu(fileName = "FlushEffect", menuName = "Four Souls/Effects/Flush")]
public class FlushEffect : CardEffect
{
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner) => gameManager != null && gameManager.CanFlush();

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginFlush(player);
    }

    public override string GetDescription() => "Monstruos o tienda al fondo de su mazo";
}
