using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Sonido "click" al pasar el mouse por encima y al hacer clic en botones y cartas, en toda la partida.
/// UI: lo que esté bajo el mouse y reciba clics (Button, cartas de la mano…). Mundo: colliders con OnMouseDown/OnMouseEnter
/// (cartas del tablero, monstruos, mazos…). El menú principal tiene sus propios sonidos (option_up/down), así que ahí no actúa.
/// </summary>
public class UiClickSounds : MonoBehaviour
{
    private const string Sfx = "click", HoverSfx = "menu_scroll";
    private const float HoverVolume = 0.4f, ClickVolume = 0.5f;

    private Component _hovered;
    private readonly List<RaycastResult> _hits = new List<RaycastResult>();
    private PointerEventData _ped;
    private EventSystem _pedOwner;
    private static readonly Dictionary<Type, bool> s_mouseTypes = new Dictionary<Type, bool>();

    private void Update()
    {
        if (SceneManager.GetActiveScene().name == AudioManager.MenuScene) { _hovered = null; return; }
        var now = FindTarget();
        if (now != _hovered)
        {
            _hovered = now;
            if (now != null) AudioManager.Play(HoverSfx, HoverVolume, 0.04f, 0.05f);
        }
        if (Input.GetMouseButtonDown(0) && now != null) AudioManager.Play(Sfx, ClickVolume, 0.02f, 0.03f);
    }

    /// <summary>Lo que se puede clickear bajo el mouse (null = nada).</summary>
    private Component FindTarget()
    {
        var es = EventSystem.current;
        if (es != null)
        {
            if (_ped == null || _pedOwner != es) { _ped = new PointerEventData(es); _pedOwner = es; }
            _ped.position = Input.mousePosition;
            _hits.Clear();
            es.RaycastAll(_ped, _hits);
            if (_hits.Count > 0)
            {
                // la UI tapa al mundo: si hay UI bajo el mouse solo cuenta la UI
                var go = ExecuteEvents.GetEventHandler<IPointerClickHandler>(_hits[0].gameObject);
                if (go == null) return null;
                // fondos que cierran algo al hacer clic en vacío y campos de texto: no son botones
                if (go.GetComponent<PreviewDismissOnEmptyClick>() != null || go.GetComponent<TMPro.TMP_InputField>() != null) return null;
                var sel = go.GetComponent<Selectable>();
                if (sel != null && !sel.IsInteractable()) return null;
                return go.transform;
            }
        }
        var cam = Camera.main;
        if (cam == null) return null;
        Vector2 wp = cam.ScreenToWorldPoint(Input.mousePosition);
        var col = Physics2D.OverlapPoint(wp);
        if (col == null) return null;
        foreach (var mb in col.GetComponents<MonoBehaviour>())
            if (mb != null && mb.enabled && HandlesMouse(mb.GetType())) return col;
        return null;
    }

    private static bool HandlesMouse(Type t)
    {
        if (s_mouseTypes.TryGetValue(t, out var v)) return v;
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        v = t.GetMethod("OnMouseDown", F) != null || t.GetMethod("OnMouseUpAsButton", F) != null || t.GetMethod("OnMouseEnter", F) != null;
        s_mouseTypes[t] = v;
        return v;
    }
}
