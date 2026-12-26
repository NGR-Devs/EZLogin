# EZLogin

Utilidad compacta de inicio de sesión rápido para Origin Online / Silkroad, diseñada con la misma estética visual de **LazyGrind**.

## Características principales

- **Interfaz compacta estilo Silkroad**: reutiliza las texturas oscuras de piedra, marcos dorados, botones de latón, barra de desplazamiento y cursor de LazyGrind.
- **Gestión segura de cuentas**: añade, edita (doble clic) y elimina cuentas múltiples. Las credenciales se cifran localmente con **AES-256-GCM + PBKDF2-SHA256** (`%LocalAppData%\EZLogin\accounts.dat`), sin contraseñas en texto plano en disco.
- **Detección automática de campos `ID` y `PW`**: localiza visualmente ambos campos en la ventana del juego en múltiples resoluciones, limpia cualquier texto previo, escribe ID y contraseña y presiona `Enter`.
- **Estado de botón interactivo**:
  - Al completarse el inicio de sesión sin errores, el programa queda en **Paused** y el botón de la cuenta cambia a borde verde y texto **`Done`**.
  - Al hacer clic de nuevo sobre **`Done`**, vuelve a **`Login`** sin reintentar el inicio de sesión.
  - Al hacer clic en **`Login`** de otra cuenta, la cuenta anterior vuelve automáticamente a **`Login`**.
- **Siempre visible (`Topmost`) sin robar foco**: se mantiene por encima de la ventana del juego usando `SetWindowPos` con `SWP_NOACTIVATE`.
- **Enfoque configurable**: espera a que el usuario enfoque el juego o, con **Auto-focus game** activado, enfoca automáticamente la ventana si está abierta.
- **Parada de seguridad por errores en naranja**: si detecta `"password entry has failed"` u otro mensaje de error en letras naranjas en la barra inferior antes de escribir o después de enviar `Enter` (mediante detección visual y WinRT OCR), se detiene inmediatamente y deja el botón en **`Login`**.
- **Cancelación rápida**: pulsa `ESC` o haz clic en el indicador de estado superior para cancelar o limpiar el bloqueo de seguridad.

## Estructura del proyecto

- `src/EZLogin.Core`: modelos, abstracciones, configuración, almacén cifrado, Win32 Interop, detectores visuales (`LoginScreenDetector`, `OrangeErrorDetector`), máquina de estados y motor de automatización.
- `src/EZLogin.Gui`: aplicación WPF (`net8.0-windows10.0.19041.0`) con recursos gráficos Silkroad y OCR WinRT.
- `tests/EZLogin.Core.Tests`: pruebas unitarias (`xUnit`).

## Compilación y pruebas

```bash
dotnet restore EZLogin.sln
dotnet build EZLogin.sln --configuration Release --no-restore
dotnet test EZLogin.sln --configuration Release --no-build --verbosity normal
```

Publicación single-file para Windows x64:

```bash
dotnet publish src/EZLogin.Gui/EZLogin.Gui.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -o artifacts/net8
```
