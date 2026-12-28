using UnityEngine;

/// <summary>
/// Clase base abstracta para todos los efectos de cartas.
/// Permite crear efectos modulares y reutilizables.
/// </summary>
public abstract class CardEffect : ScriptableObject
{
    [TextArea(2, 4)]
    [Tooltip("Descripción del efecto (para debugging)")]
    public string effectName = "Card Effect";

    /// <summary>
    /// Indica si este efecto requiere que el jugador seleccione un objetivo.
    /// </summary>
    public virtual bool RequiresTarget => false;

    /// <summary>
    /// Tipos de objetivos permitidos para este efecto (si RequiresTarget == true)
    /// </summary>
    public virtual TargetType[] AllowedTargets => System.Array.Empty<TargetType>();

    /// <summary>Objetivo jugador: no se puede elegir a quien juega la carta (Joker: "mira la mano de OTRO jugador").</summary>
    public virtual bool ExcludeSelfTarget => false;

    /// <summary>
    /// Ejecuta el efecto de la carta. Puede recibir un objetivo opcional.
    /// </summary>
    public void Execute(PlayerData player, CardData card, GameManager gameManager, TargetSelection target = null)
    {
        if (this is RollModifierEffect && gameManager != null)
        {
            // La tirada elegida al jugarlo (en la cadena) es la que modifica
            gameManager.SetPreferredRollTarget(target);
            try { ExecuteInternal(player, card, gameManager, target); }
            finally { gameManager.SetPreferredRollTarget(null); }
            return;
        }
        ExecuteInternal(player, card, gameManager, target);
    }

    /// <summary>
    /// Implementación concreta del efecto (con objetivo opcional)
    /// </summary>
    protected abstract void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target);

    /// <summary>
    /// Verifica si el efecto puede ser ejecutado.
    /// </summary>
    /// <summary>
    /// ¿Tiene sentido jugar la carta ahora? (p.ej. una carta de cancelar sin nada que cancelar no se
    /// puede jugar). Se consulta al jugarla y al decidir si abre una ventana de respuesta.
    /// </summary>
    public virtual bool CanPlayNow(GameManager gameManager) { return true; }
    /// <summary>Versión que conoce al jugador que lo activa (efectos que dependen de él, p.ej. Boomerang). Por defecto usa la otra.</summary>
    public virtual bool CanPlayNow(GameManager gameManager, PlayerData owner) { return CanPlayNow(gameManager); }

    /// <summary>Disparadores de objetos: false si el efecto no tendría sobre qué actuar (no entra en la cadena). Ej: Brimstone sin otro jugador vivo.</summary>
    public virtual bool CanTrigger(GameManager gameManager, PlayerData owner) { return true; }
    /// <summary>Igual que CanTrigger, pero conociendo el suceso (p.ej. quién tiró el dado: Dead Bird). Por defecto usa CanTrigger.</summary>
    public virtual bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx) { return CanTrigger(gameManager, owner); }

    public virtual bool CanExecute(PlayerData player, CardData card, GameManager gameManager)
    {
        return true;
    }

    /// <summary>
    /// Obtiene una descripción legible del efecto.
    /// </summary>
    public virtual string GetDescription()
    {
        return effectName;
    }
}
