using UnityEngine;

/// <summary>
/// Reloj de la partida: igual que Time.unscaledTime pero se detiene mientras la partida está en pausa (pausa del host o
/// esperando a un jugador desconectado). Los plazos de la lógica (ventana de respuesta de la cadena, decisiones, votaciones,
/// preguntas de habitación...) usan este reloj para que nada caduque durante la pausa.
/// </summary>
public static class GameClock
{
    /// <summary>"Sin límite" para las esperas de decisiones: todo lo resuelven los jugadores (no hay tiempos que decidan solos).</summary>
    public const float NoLimit = 10000000f;

    private static float s_pausedTotal;
    private static float s_pauseStart = -1f;

    public static bool Paused => s_pauseStart >= 0f;

    public static float Now => Time.unscaledTime - s_pausedTotal - (Paused ? Time.unscaledTime - s_pauseStart : 0f);

    public static float DeltaTime => Paused ? 0f : Time.unscaledDeltaTime;

    public static void SetPaused(bool paused)
    {
        if (paused == Paused) return;
        if (paused) s_pauseStart = Time.unscaledTime;
        else { s_pausedTotal += Time.unscaledTime - s_pauseStart; s_pauseStart = -1f; }
    }

    /// <summary>Partida nueva / vuelta al menú: sin pausa.</summary>
    public static void Reset()
    {
        if (Paused) SetPaused(false);
    }
}
