<p align="center">
  <img src="images/header.png" alt="QTranslateNext" width="720" />
</p>

<h1 align="center">QTranslateNext</h1>

<p align="center">
  <strong>Tu traductor de escritorio, instantáneo, con IA, sin límites ni complicaciones.</strong><br/>
  Selecciona texto en cualquier aplicación, pulsa un atajo y traduce en segundos.
</p>

<p align="center">
  Windows 10 / 11 · v0.9.0 · Sin telemetría · Usa tu propio LLM (local o en la nube)
</p>

---

<p align="center">
  <img src="images/ui-main.png" alt="Ventana principal de QTranslateNext traduciendo en tiempo real" width="640" />
</p>

## ¿Por qué QTranslateNext?

Traducir en el día a día no debería obligarte a abrir el navegador, pelear con límites de caracteres ni depender de suscripciones. **QTranslateNext** vive discreto en tu bandeja del sistema y está diseñado alrededor de una sola idea: **simplicidad y velocidad**.

- **Cero fricción:** Selecciona texto en cualquier programa y pulsa `Ctrl+Alt+Q`, o haz **doble copia (`Ctrl+C` + `Ctrl+C`)** como en DeepL.
- **Reemplaza texto al vuelo:** ¿Estás escribiendo un correo, un documento o un chat? Traduce tu selección y pulsa **Reemplazar** (`Ctrl+Shift+Enter`) para sustituirla directamente en tu editor.
- **Detección automática real:** Configura tus dos idiomas habituales (por ejemplo, español e inglés) y olvídate de cambiar selectores: detecta el idioma al instante en tu propio equipo y, si un texto corto confunde al detector local, tu modelo lo respalda sin interrumpir la traducción.
- **La interfaz en tu idioma:** Español e inglés vienen integrados de fábrica (se elige según el sistema), y puedes cambiarlos al instante sin reiniciar. ¿Quieres la app en francés, alemán o japonés? Escribe o elige el idioma en **Ajustes → Apariencia**, pulsa **Traducir interfaz** y tu propio modelo genera el archivo de idioma; también puedes abrirlo y retocarlo a mano en un clic.
- **Tu modelo, tus reglas:** Funciona con **Ollama** o **LM Studio** (100 % privado, sin salir de tu PC), **OpenAI** o cualquier API compatible. Sin límites artificiales de palabras.
- **Respuestas en vivo:** La traducción aparece palabra a palabra en streaming, con caché local instantánea para no repetir consultas.
- **Ligero y a tu gusto:** Ventana compacta (640×360) que no estorba y vuelve a su tamaño limpio al reiniciar. Incluye temas **Oscuro**, **Suave**, **Claro** y **Sistema**.

---

## Aspecto y temas

<p align="center">
  <img src="images/themes-preview.webp" alt="Vista previa animada de los temas Oscuro, Suave y Claro" width="640" />
</p>

---

## Primeros pasos (en 2 minutos)

### 1. Descarga y ejecuta
1. Descarga `QTranslateNext.App.exe` desde la sección de [Releases](https://github.com/FrkL81/QTranslateNext/releases) *(requiere Windows 10/11 y .NET 10 Desktop Runtime)*.
2. Ábrelo: verás su icono en la bandeja del sistema (junto al reloj).

### 2. Conecta tu modelo de IA
La primera vez, abre **Ajustes → Conexión** y rellena solo tres datos:

<p align="center">
  <img src="images/ui-settings.png" alt="Configuración sencilla de endpoint y modelo en Ajustes" width="520" />
</p>

- **Endpoint:** La dirección de tu motor de IA. Por ejemplo:
  - **Ollama local:** `http://localhost:11434/v1`
  - **LM Studio local:** `http://localhost:1234/v1`
  - **OpenAI:** `https://api.openai.com/v1`
- **Clave API:** Déjala vacía si usas un modelo local. Si usas un servicio en la nube, tu clave se guarda cifrada localmente con Windows DPAPI.
- **Modelo:** Pulsa **Listar modelos**, elige el que prefieras y pulsa **Probar conexión** para verificar una traducción real. Pulsa **Guardar** y ¡listo!

> **¿Cómo funciona la autodetección?**  
> En **Ajustes → Idiomas y perfil** eliges tu idioma principal (p. ej. `es`) y secundario (p. ej. `en`). Con ambos selectores en `auto`, si seleccionas texto en inglés traducirá al español; si seleccionas texto en español, al inglés. Si el detector local no puede decidir, el modelo identifica el código BCP 47 (puedes desactivar este respaldo en el mismo apartado) y, si aun así no se determina, la barra muestra `auto → ...` en lugar de un idioma desconocido.
>
> **Nota:** Personalmente, utilizo [FreeLLMAPI](https://github.com/tashfeenahmed/freellmapi), priorizando los modelos que ofrecen una mayor velocidad de respuesta.

---

## Uso diario y atajos

| Qué quieres hacer | Atajo |
| :--- | :--- |
| **Traducir texto seleccionado** en otra app | `Ctrl+Alt+Q` |
| **Traducir con doble copia** | `Ctrl+C` dos veces rápido |
| **Mostrar u ocultar la ventana** | `Ctrl+Alt+W` |
| **Traducir lo escrito/pegado** en la ventana | `Ctrl+Enter` *(o botón **Traducir**)* |
| **Reemplazar la selección** en la app de origen | `Ctrl+Shift+Enter` *(o botón **Reemplazar**)* |
| **Copiar la traducción** | `Ctrl+Shift+C` |
| **Intercambiar idiomas** | `Ctrl+Shift+S` |
| **Cancelar o ocultar ventana** | `Esc` |

Todos los atajos son personalizables en **Ajustes → Atajos**.

---

## Detalles que suman sin complicarte

- **Estilos listos para usar:** Cambia entre los perfiles *Standard*, *Technical*, *Programming* (respeta el código y solo traduce comentarios/textos), *Academic* e *Informal*.
- **Glosario personal (`terminology.json`):** ¿Hay términos técnicos que siempre deben traducirse igual? Agrégalos en un JSON simple dentro de tu carpeta de datos (*Ajustes → Datos → Abrir carpeta de datos*) y se aplicarán automáticamente cuando aparezcan en el texto.
- **Historial con favoritos:** Consulta, busca o marca tus traducciones frecuentes sin volver a gastar peticiones al modelo. Si prefieres no guardar nada, desactiva el historial con un clic.
- **Privacidad real:** Cero telemetría. Tus textos únicamente se envían al endpoint que tú configures.
- **Interfaz traducible sin recompilar:** Los archivos de idioma viven en `%AppData%\QTranslateNext\locales\`. Genera uno con tu modelo, ábrelo con **Abrir JSON** para corregir cualquier texto o vuelve al original con **Restablecer**.

---

## ¿Necesitas información técnica o quieres compilarlo?

Consulta la guía técnica en **[DEVELOPMENT.md](DEVELOPMENT.md)** para instrucciones de compilación, publicación portable, arquitectura del proyecto, ubicación de logs y batería de pruebas manuales.

---

<p align="center">
  Creado por <a href="https://github.com/FrkL81">FrkL81</a>
</p>