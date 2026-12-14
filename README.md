# QTranslateNext

Herramienta de escritorio para Windows 10/11 que traduce texto seleccionado con un modelo LLM compatible con OpenAI. Ventana compacta, resultados en streaming, atajos globales y residente en la bandeja. Sin telemetría.

Implementación del MVP según `spec.md` v0.4.1 y `contracts.md` v2 (documentación de diseño en `docs/`, carpeta ignorada por git).

## Requisitos

- Windows 10/11
- .NET 10 SDK (fijado en `global.json`)
- Un endpoint compatible con la API de OpenAI (OpenAI, Ollama, LM Studio, un gateway propio, etc.)

No hay modelo ni endpoint por defecto: debes configurarlos.

## Compilación y ejecución

```powershell
dotnet build -c Release
dotnet test
dotnet run --project src/QTranslateNext.App
```

Para probar la interfaz sin un modelo real:

```powershell
$env:QTN_MOCK = "1"
dotnet run --project src/QTranslateNext.App
```

`QTN_MOCK=1` activa un proveedor simulado que emite el texto por fragmentos; permite comprobar el streaming y la cancelación.

## Configuración de un modelo

1. Abre **Ajustes** (botón de la barra superior o menú de bandeja).
2. Pestaña **Conexión**:
   - **Endpoint**: p. ej. `http://localhost:11434/v1` (Ollama) o `https://api.openai.com/v1`.
   - **Clave API**: opcional con proveedores locales; se guarda cifrada con DPAPI, nunca en `settings.json`.
   - **Modelo**: escríbelo o usa **Listar modelos** (`GET {endpoint}/models`).
   - **Probar conexión** valida el endpoint y la clave antes de guardar.
3. Pestaña **Idiomas y perfil**: elige principal, secundario y perfil (`Standard`, `Technical`, `Programming`, `Academic`, `Informal`).
4. Pulsa **Guardar**. El indicador de la barra muestra `proveedor · modelo`.

Con origen `auto`, el detector local (Lingua, modo de baja precisión) decide: si detecta el idioma principal traduce al secundario; en cualquier otro caso, al principal.

Si el proveedor devuelve un error de clave, límite de uso o caída, la ventana muestra un mensaje claro y un botón **Reintentar**. No se muestra texto parcial como si fuera la traducción completa. Si el modelo agota su contexto, la aplicación ofrece traducir por partes automáticamente.

## Atajos

| Atajo | Acción |
| :--- | :--- |
| `Ctrl+Alt+Q` | Captura la selección de la aplicación activa y traduce |
| `Ctrl+C` dos veces (≤ 500 ms) | Traduce el contenido del portapapeles |
| `Ctrl+Alt+Space` | Muestra/oculta la ventana |
| `Ctrl+Enter` | Traducir ahora |
| `Esc` | Cancela si está traduciendo; si no, oculta la ventana |
| `Ctrl+Shift+C` | Copiar la traducción |
| `Ctrl+L` | Foco en el texto de origen |
| `Ctrl+Shift+S` | Intercambiar idiomas |

Todos son configurables en **Ajustes**. La bandeja ofrece *Mostrar*, *Traducir portapapeles*, *Pausar atajos*, *Ajustes* y *Salir*. La ventana se muestra **antes** de capturar el texto para no añadir latencia.

## Datos de usuario

Todo en `%AppData%\QTranslateNext\`:

```text
settings.json        Ajustes (sin secretos)
profiles.json        Perfiles
terminology.json     Memoria terminológica (editable a mano)
prompts\             Sobrescrituras de los prompts embebidos
qtranslate.db        Historial + caché (tabla única Translations)
secrets.dat          Claves cifradas con DPAPI
```

El botón **Abrir carpeta de datos** (pestaña *Datos*) abre esta carpeta. Con `SaveTranslations=false` no se guarda historial ni caché; **Limpiar** conserva los favoritos. Para depurar o usar otra carpeta se puede definir `QTN_DATA_DIR`.

## Arquitectura

- `src/QTranslateNext.Core`: modelos, interfaces y lógica pura (sin UI ni E/S directa).
- `src/QTranslateNext.Infrastructure`: SQLite, JSON, proveedor OpenAI-compatible, Lingua, DPAPI y servicios Win32.
- `src/QTranslateNext.App`: Avalonia + MVVM + DI, bandeja, atajos y ventanas.
- `tests`: pruebas unitarias, de integración y contractuales.

La dependencia apunta siempre hacia el Core (contracts §1). Sin telemetría; la única salida de red es el endpoint configurado.

## Lista de pruebas manuales

1. **Traducción corta**: escribe "Hola mundo" con `auto → en`, pulsa `Ctrl+Enter`; aparece "Hello world" en streaming.
2. **Texto largo**: pega un párrafo extenso; comprueba que el texto va apareciendo y que la ventana sigue respondiendo.
3. **Cancelar**: inicia un texto largo y pulsa **Cancelar** o `Esc`; el estado pasa a *Cancelado* y no se guarda un resultado parcial.
4. **Cambio de idioma**: alterna entre `es→en`, `en→es` y un par forzado (`de→es`); el resultado respeta la selección.
5. **Detección `auto`**: con idioma principal `es`, pega texto en inglés y comprueba que traduce a `es`.
6. **Perfil Programming**: traduce código con comentarios; los identificadores y la sintaxis no se traducen.
7. **Terminología**: añade `repository → repositorio` en `terminology.json`, traduce un texto que contenga esa palabra y verifica que se usa la traducción obligatoria.
8. **Caché**: repite la misma traducción; el estado indica *Desde caché* y la respuesta aparece de forma inmediata (< 100 ms).
9. **Error de clave**: configura una clave inválida y traduce; debe aparecer un mensaje sobre clave inválida con **Reintentar**.
10. **Endpoint caído**: apunta a un puerto sin servicio; mensaje de conexión y **Reintentar**, sin bloqueo de la UI.
11. **Límite de uso (429)**: con un gateway que devuelva 429, se reintenta una vez y se muestra el mensaje si persiste.
12. **Atajo sobre selección**: selecciona texto en otra aplicación y pulsa `Ctrl+Alt+Q`; la ventana aparece y traduce esa selección.
13. **Doble copia**: copia un texto dos veces seguidas en otra app; se abre la ventana con esa traducción.
14. **Sin selección**: pulsa `Ctrl+Alt+Q` sin seleccionar nada; la ventana se abre vacía con el foco en el origen (no usa el portapapeles antiguo).
15. **Bandeja**: cierra la ventana (X) y comprueba que el proceso sigue vivo y el atajo funciona; menú *Pausar atajos* y *Salir*.
16. **Historial**: abre el panel, busca por texto, filtra por idioma, marca un favorito, limpia y comprueba que el favorito permanece; pulsa **Usar** en una entrada y comprueba que no hay llamada al proveedor.
17. **Temas**: cambia entre Oscuro, Claro y Sistema; el cambio se aplica al instante y se conserva al reiniciar.
18. **Listar modelos y probar conexión**: con Ollama o un gateway compatible, verifica ambos botones y guarda el modelo elegido.

## Límites conocidos

- Windows es el único objetivo del MVP. La captura por `Ctrl+C` simulado puede fallar en aplicaciones elevadas (administrador) o que bloqueen la inyección de teclas; la doble copia es la alternativa robusta.
- Restaurar el portapapeles garantiza solo texto; otros formatos (imágenes, archivos) pueden perderse.
- Los hooks de teclado pasivos pueden ser detectados por algunos antivirus.
- No hay editor visual de terminología ni de prompts en el MVP: se editan archivos a mano.
- Sin OCR, sin sincronización entre dispositivos y sin alternativas/explicaciones de traducción (post-MVP).

Detalle de ejecución, desviaciones y dependencias: `docs/reportes/reporte_001.md`.
