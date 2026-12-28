using UnityEngine;

/// <summary>El dueño del efecto (jugador activo) puede atacar N veces adicionales este turno (XL Floor!: cualquiera; Big Spider: solo mazo).</summary>
[CreateAssetMenu(fileName = "GrantExtraAttackEffect", menuName = "Four Souls/Effects/Grant Extra Attack")]
public class GrantExtraAttackEffect : CardEffect
{
    public int count = 1;
    [Tooltip("El ataque extra solo puede usarse contra el mazo de monstruos (Big Spider)")]
    public bool deckOnly = false;
    [Tooltip("\"Debe atacar\": no puede terminar el turno hasta usar estos ataques (Ambush, Conquest)")]
    public bool mandatory = false;
    [Tooltip("Al morir: solo si lo mató una tirada de ataque de este valor (Gaper: 6). 0 = siempre")]
    public int requireKillRoll = 0;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        var who = gameManager.GetCurrentPlayer() ?? player;
        gameManager.GrantExtraAttack(who, count, deckOnly, mandatory);
    }

    public override string GetDescription() => requireKillRoll > 0
        ? $"Si murió con una tirada de ataque de {requireKillRoll}, el jugador activo debe atacar {count} vez(ces) adicional(es) al mazo de monstruos"
        : mandatory
        ? (deckOnly ? $"El jugador activo debe atacar al mazo de monstruos {count} vez(ces) este turno" : $"El jugador activo debe atacar {count} vez(ces) adicional(es)")
        : $"El jugador activo puede atacar {count} vez(ces) adicional(es)";
}
