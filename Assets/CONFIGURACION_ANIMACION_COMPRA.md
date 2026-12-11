# Configuración de Animaciones de Compra en Unity

## 📋 Requisitos Previos

### 1. **DOTween** debe estar instalado
- Si no lo tienes, descárgalo desde el Asset Store o Package Manager
- Verifica que esté importado correctamente en el proyecto

### 2. **EventSystem** en la escena
- Debe haber un objeto `EventSystem` en tu escena
- Si no existe: `GameObject → UI → Event System`

---

## 🎯 Configuración de CardPreviewUI

### Objeto en Escena: `CardPreviewUI`

#### Componentes requeridos:
- `CardPreviewUI` (script)
- Canvas padre configurado

#### Inspector - Campos a configurar:

**Referencias Básicas:**
- `previewImage`: La imagen que muestra la carta ampliada
- `previewContainer`: RectTransform del contenedor de la preview
- `useButton`: Botón "Usar/Comprar"
- `cancelButton`: Botón "Cancelar"

**Materiales:**
- `grayscaleMaterial`: Material para mostrar cartas en B/N (opcional)

**Animación de Compra:**
- `purchaseAnimationDuration`: `0.6` (segundos)
- `purchaseCardPrefab`: **DEJAR VACÍO** (el script crea la carta automáticamente)

#### ⚠️ IMPORTANTE:
- **NO asignes** `purchaseCardPrefab` - déjalo en `None`
- El script crea dinámicamente la carta voladora con el sprite correcto

---

## 🎯 Configuración de TreasureDeckUI

### Objeto en Escena: `MazoTesoros` (o como lo tengas nombrado)

#### Componentes requeridos:
- **UNO de estos dos** (dependiendo de si es UI o world-space):
  - `Image` (si está en un Canvas)
  - `SpriteRenderer` (si está en el mundo 3D)
- `TreasureDeckUI` (script)
- Si es world-space: `BoxCollider2D` (se crea automáticamente)

#### Inspector - Campos a configurar:

**Configuración:**
- `treasureBackSprite`: Sprite del dorso de las cartas de tesoro
  - Este es el sprite que se muestra en el mazo
  - Se usa como fallback si la carta comprada no tiene sprite

**Animación de Hover:**
- `hoverScaleFactor`: `1.08` (escala al pasar el mouse)
- `hoverTweenDuration`: `0.15` (duración de la animación)

**Compra:**
- `buyCost`: `10` (costo en monedas)

**Animación de Compra:**
- `purchaseAnimationDuration`: `0.6` (segundos)
- `purchaseCardPrefab`: **DEJAR VACÍO** (el script crea la carta automáticamente)

#### ⚠️ IMPORTANTE:
- **NO asignes** `purchaseCardPrefab` - déjalo en `None`
- El script crea dinámicamente la carta voladora con el sprite correcto

---

## 🏪 Configuración de TreasureShopManager

### Objeto en Escena: `TreasureShopManager`

#### Componentes requeridos:
- `TreasureShopManager` (script)

#### Inspector - Campos a configurar:

**Shop Slots:**
- `treasureSlots`: Lista de `TreasureSlot` en la escena
  - Arrastra aquí los slots de tienda (máximo 4)
  - Estos slots deben tener el componente `TreasureSlot`

**Configuration:**
- `initialSlotCount`: `2` (o cuantos slots quieras al inicio)

**Prefab (opcional):**
- `treasureCardPrefab`: Prefab de carta para los slots (opcional)

**Deck Buy UI (opcional):**
- `treasureDeckUI`: Referencia al componente `TreasureDeckUI` (opcional)

---

## 🎴 Configuración de TreasureSlot

### Objetos en Escena: Slots individuales de la tienda

Cada slot debe tener:
- `SpriteRenderer` o `Image` para mostrar la carta
- `TreasureSlot` (script)
- `Collider2D` (BoxCollider2D o similar) para detectar clicks

#### Inspector - Campos a configurar:
- Los campos se configuran automáticamente por el `TreasureShopManager`
- Solo asegúrate de que el slot sea clickeable (tiene collider)

---

## 🎮 Configuración de PlayerBoardDisplay

### Objetos en Escena: Tableros de cada jugador

#### Componentes requeridos:
- `PlayerBoardDisplay` (script)
- Canvas (puede ser world-space o screen-space)

#### Inspector - Campos a configurar:

**Referencias de Items:**
- `itemsContainer`: Transform/RectTransform donde aparecerán los tesoros comprados
  - Este es el destino de la animación de compra
  - Debe estar asignado correctamente

**Layout de Items:**
- `maxItemsPerRow`: `5` (cartas por fila)
- `itemSpacing`: `1.5` o similar (espacio entre cartas)
- `rowSpacing`: `2.0` o similar (espacio entre filas)

#### ⚠️ CRÍTICO:
- **`itemsContainer` DEBE estar asignado** - es el destino de la animación
- Puede ser un RectTransform (UI) o Transform (world-space)

---

## 📊 UIRegistry

### Configuración automática
- Asegúrate de que el `UIRegistry` esté registrando los `PlayerBoardDisplay`
- Esto se hace automáticamente cuando los jugadores se crean
- Es necesario para que las animaciones encuentren el tablero correcto

---

## 🔧 Troubleshooting

### La carta aparece en el centro de la pantalla:

**Posibles causas:**
1. **Camera.main es null**
   - Solución: Asegúrate de que tu cámara principal tenga el tag "MainCamera"

2. **itemsContainer no está asignado**
   - Solución: En PlayerBoardDisplay, asigna el Transform/RectTransform destino

3. **Posiciones incorrectas**
   - Mira los logs en consola:
     - `[CardPreviewUI] Configuración inicial...`
     - `[TreasureDeckUI] Configuración inicial...`
   - Verifica que startScreenPos y endScreenPos tengan valores razonables (dentro de 0-ScreenWidth y 0-ScreenHeight)

### El sprite de la carta es incorrecto:

**Posibles causas:**
1. **CardData.frontSprite no está asignado**
   - Solución: En el ScriptableObject de la carta, asigna el sprite en `frontSprite`

2. **frontSpritePath está mal**
   - Solución: Si usas Resources.Load, verifica que el path sea correcto

3. **purchaseCardPrefab está asignado**
   - Solución: DEJA VACÍO el campo `purchaseCardPrefab` en ambos scripts

### La animación no se mueve:

**Posibles causas:**
1. **DOTween no está inicializado**
   - Solución: Verifica que DOTween esté correctamente importado

2. **Las posiciones son iguales**
   - Mira los logs para ver si startScreenPos == endScreenPos

---

## ✅ Checklist de Configuración

- [ ] DOTween importado y funcionando
- [ ] EventSystem en la escena
- [ ] Camera.main tiene tag "MainCamera"
- [ ] CardPreviewUI: `purchaseCardPrefab` = None
- [ ] TreasureDeckUI: `treasureBackSprite` asignado
- [ ] TreasureDeckUI: `purchaseCardPrefab` = None
- [ ] PlayerBoardDisplay: `itemsContainer` asignado
- [ ] TreasureShopManager: `treasureSlots` asignados
- [ ] Todas las cartas tienen `frontSprite` o `frontSpritePath` correcto
- [ ] UIRegistry registra los PlayerBoardDisplay correctamente

---

## 🎬 Flujo de la Animación

1. Click en "Comprar" (tienda) o click en mazo de tesoros
2. Se valida la compra (monedas, permisos, etc.)
3. Se realiza la compra (el objeto se otorga al jugador)
4. Se crea una carta voladora (UI Canvas Overlay)
5. La carta aparece en la posición del origen (slot/mazo)
6. Vuela con un arco hacia itemsContainer del jugador
7. Se destruye al llegar
8. PlayerBoardDisplay refresca y muestra el objeto en su grid

---

## 📝 Notas Adicionales

- La animación dura 0.6 segundos por defecto
- La carta vuela a escala 0.3 → 0.2 (pequeña pero visible)
- El arco es de 200 píxeles hacia arriba
- Todo se anima en Screen Space (coordenadas de pantalla)
- No necesitas asignar ningún prefab - se crean dinámicamente
