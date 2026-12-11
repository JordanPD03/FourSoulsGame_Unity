using UnityEngine;

/// <summary>Descarta la habitación actual y voltea la siguiente.</summary>
[CreateAssetMenu(fileName = "DiscardCurrentRoomEffect", menuName = "Four Souls/Effects/Room - Discard Room")]
public class DiscardCurrentRoomEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        // Solo si la habitación que dispara el efecto sigue siendo la actual (no descartar la siguiente por error)
        if (card != null && gameManager.CurrentRoom != card) return;
        gameManager.DiscardCurrentRoom(true);
    }

    public override string GetDescription() => "Descarta esta habitación";
}
