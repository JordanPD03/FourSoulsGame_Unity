using UnityEngine;

/// <summary>El dueño del efecto (jugador activo) puede atacar N veces adicionales este turno (XL Floor!: cualquiera; Big Spider: solo mazo).</summary>
[CreateAssetMenu(fileName = "GrantExtraAttackEffect", menuName = "Four Souls/Effects/Grant Extra Attack")]
public class GrantExtraAttackEffect : CardEffect
{
    public int count = 1;
    [Tooltip("El ataque extra solo puede usarse contra el mazo de monstruos (Big Spider)")]
    public bool deckOnly = false;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        var who = gameManager.GetCurrentPlayer() ?? player;
        gameManager.GrantExtraAttack(who, count, deckOnly);
    }

    public override string GetDescription() => $"El jugador activo puede atacar {count} vez(ces) adicional(es)";
}
