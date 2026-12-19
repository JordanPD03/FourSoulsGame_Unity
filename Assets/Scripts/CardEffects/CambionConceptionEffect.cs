using UnityEngine;

[CreateAssetMenu(fileName = "CambionConceptionEffect", menuName = "Four Souls/Effects/Cambion Conception - Damage Counters")]
public class CambionConceptionEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        int dmg = gameManager.CurrentTrigger != null ? gameManager.CurrentTrigger.amount : 1;
        gameManager.CambionConception(player, card, dmg);
    }

    public override string GetDescription() => "Pon contadores iguales al daño recibido; con 6+, quita 6 y gana +1 tesoro";
}
