using UnityEngine;

/// <summary>Un monstruo de la mesa (al azar) va al descarte y se repone con el mazo (I Am Error).</summary>
[CreateAssetMenu(fileName = "ReplaceMonsterEffect", menuName = "Four Souls/Effects/Room - Replace Monster")]
public class ReplaceMonsterEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.ReplaceRandomMonster();
    }

    public override string GetDescription() => "Reemplaza un monstruo";
}
