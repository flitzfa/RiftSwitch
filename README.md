# Rift Switch

Cambio de cuentas de Riot con un clic para Windows 11. Elegís una cuenta, Rift Switch cierra Riot, pone la sesión de esa cuenta y vuelve a abrir Riot ya logueado, sin escribir la contraseña.

- **Rápido:** ~7 s para cambiar a una cuenta con sesión guardada (antes de la 2.1, ~41 s).
- **Portable:** un solo `.exe`, sin instalación. C# y Windows Forms sobre .NET Framework 4.8.1, que ya viene con Windows.
- **Seguro:** contraseñas en el Administrador de credenciales de Windows, sesiones cifradas con DPAPI, nada sale de tu PC.
- **Lindo:** identidad de flitzfa.com.ar (crema y verde salvia, Plus Jakarta Sans, Space Mono y Newsreader cursiva), con nivel, rangos y estadísticas de LoL de cada cuenta.

> Aplicación independiente, sin afiliación ni aprobación de Riot Games.

## Contenido

- [Instalar](#instalar)
- [Usar](#usar)
- [Cómo funciona](#cómo-funciona)
- [Datos y privacidad](#datos-y-privacidad)
- [Compilar](#compilar)
- [Pruebas](#pruebas)
- [Estructura del código](#estructura-del-código)
- [Límites](#límites)
- [Cambios](#cambios)

## Instalar

1. Bajá `RiftSwitch.exe` de la última versión en [Releases](../../releases).
2. Ponelo en cualquier carpeta y abrilo con tu usuario habitual (sin administrador).

No necesita nada más: el compilador y el runtime de .NET Framework 4.8.1 ya vienen con Windows 10 y 11.

## Usar

### Cambiar de cuenta

**Doble clic** en una cuenta (o Enter, o el botón **Abrir Riot con…**). Rift Switch:

1. cierra Riot Client y el cliente de LoL (si hay una partida abierta no hace nada; si solo está el cliente de LoL, te pregunta antes),
2. guarda la sesión de la cuenta que estaba adentro,
3. pone la sesión guardada de la cuenta nueva y abre Riot ya logueado,
4. si elegiste un juego para esa cuenta (LoL o VALORANT), lo abre también.

**Primera vez con cada cuenta** (todavía no tiene sesión guardada): Rift Switch abre Riot y escribe usuario y contraseña en el formulario oficial, marca **Stay signed in** y entra. No toques el teclado esos segundos. Si Riot pide captcha o código de verificación, completalo vos. Desde ahí esa cuenta entra directo.

Si nada de eso funciona, aparece el **asistente**: copiar usuario, copiar contraseña por 12 s o verla por 10 s.

La tarjeta muestra **EN USO** en la cuenta activa y si ya tiene **sesión guardada**.

### Más rápido todavía

- **Bandeja:** al minimizar, Rift Switch queda junto al reloj. Clic derecho → elegís la cuenta.
- **Acceso directo:** seleccioná una cuenta → **Crear atajo**. Aparece «Riot · Alias» en el escritorio: doble clic y entrás con esa cuenta sin abrir la ventana.
- **Línea de comandos:** `RiftSwitch.exe --cuenta "Alias"` (sirve el alias o el identificador). Si Rift Switch ya está abierto, le pasa el pedido a esa ventana.
- **Cerrar Riot:** cierra el cliente guardando la sesión de la cuenta activa.

### Atajos de teclado

| Tecla | Acción |
|---|---|
| Enter | Entrar con la cuenta seleccionada |
| Espacio | Ver perfil y rangos |
| F2 | Editar |
| Supr | Eliminar |
| Alt + ↑ / ↓ | Mover la cuenta (con «Mi orden») |
| Flechas | Moverse por la grilla |

### Ventana ancha

Con la ventana ancha las tarjetas se acomodan en dos o tres columnas y a la derecha aparece el **detalle de la cuenta**: nivel, rangos de Solo/Dúo y Flexible, últimas 10 partidas, campeones más jugados, esencia azul, RP y honor, y los botones Ver en OP.GG, Editar y Crear atajo. En ventana angosta, las pestañas y el filtro de liga se acomodan debajo para que nada se pise. La ventana recuerda su tamaño y si estaba maximizada.

### Estadísticas

La pestaña **Estadísticas** junta todas tus cuentas: mejor rango en SoloQ y Flex, partidas rankeadas, % de victorias, esencia azul y RP totales, cuentas por liga, nivel por cuenta, victorias en SoloQ por cuenta (con la marca del 50 %), campeones más jugados sumando la maestría de todas las cuentas y la forma reciente de cada una.

### Nivel, rango e íconos

Los datos salen del **cliente de LoL** abierto en tu PC, por su API local (`127.0.0.1`): no hace falta clave de Riot. Mientras LoL está abierto se leen cada 45 s (cada 5 s en los minutos después de entrar) y se guarda una foto por cuenta, así ves los datos de todas aunque estés en otra.

Los íconos de invocador y los retratos de campeones salen del cliente o, si está cerrado, de Data Dragon (`ddragon.leagueoflegends.com`). Los emblemas de liga, del cliente o de CommunityDragon (`raw.communitydragon.org`). Se bajan una vez y quedan en `%LOCALAPPDATA%\RiftSwitch\icons`. Son imágenes de Riot Games y no van incluidas en el programa.

### Ordenar y filtrar

Arriba de la lista: **Mi orden** (el tuyo), **SoloQ** o **Flex** (de mayor a menor, contando liga, división y LP) y **Nivel**. El desplegable **Liga** muestra solo las cuentas de una liga. La elección se recuerda.

### Ajustes

- Escribir usuario y contraseña solo cuando la sesión venció (activado por defecto).
- Cerrar el cliente de LoL sin preguntar.
- Ruta de `RiotClientServices.exe` (se detecta sola; se comprueba la firma de Riot antes de abrirlo).
- **Ver registro:** `%LOCALAPPDATA%\RiftSwitch\debug.log`, con cada paso del cambio y sus tiempos. Nunca incluye contraseñas ni tokens.

## Cómo funciona

Riot Client guarda la sesión de «Stay signed in» en `%LOCALAPPDATA%\Riot Games\Riot Client\Data` (`RiotGamesPrivateSettings.yaml` y la carpeta `Sessions`). Rift Switch guarda una copia cifrada de esos archivos por cuenta y los intercambia con Riot cerrado.

```mermaid
flowchart TD
    A[Elegís una cuenta] --> B{¿Hay partida abierta?}
    B -- sí --> X[No hace nada]
    B -- no --> C[Pregunta a la API local de quién es la sesión abierta]
    C --> D[Cierra Riot por su API: process-control quit]
    D --> E[Guarda la sesión saliente en la cuenta dueña del PUUID]
    E --> F{¿La cuenta nueva tiene sesión guardada?}
    F -- sí --> G[Restaura sus archivos y abre Riot]
    G --> H{¿Riot la acepta?}
    H -- sí --> L[Listo: ~7 s]
    H -- no, venció --> I
    F -- no --> I[Abre Riot y entra con la contraseña]
    I --> J[API local si no hay captcha → si no, teclado simulado en el formulario oficial, marcando Stay signed in]
    J --> K[Guarda la sesión nueva]
    K --> L2[Listo: ~16 s, solo la primera vez]
```

**Para no mezclar sesiones**, Rift Switch consulta la API local de Riot Client (`127.0.0.1`, con la clave del `lockfile` que crea Riot) y lee el identificador público de la cuenta (PUUID). Si la sesión abierta es de una cuenta que no está en la lista, no se guarda en ninguna.

**El teclado simulado** escribe usuario → Tab → contraseña → 6 Tab → Espacio (marca «Stay signed in») → 6 Shift+Tab → Enter. Solo escribe mientras la ventana de Riot está al frente: si cambiás de ventana se detiene, para no mandar datos a otra aplicación. La cantidad de Tab está en `TabsToStaySignedIn` (`src/Switcher.cs`).

## Datos y privacidad

| Qué | Dónde | Protección |
|---|---|---|
| Contraseñas | Administrador de credenciales de Windows (`RiftSwitch/account/<id>`) | Las de Windows para tu usuario |
| Sesiones | `%LOCALAPPDATA%\RiftSwitch\sessions\<id>\` | Cifradas con DPAPI para tu usuario de Windows |
| Cuentas y ajustes | `%LOCALAPPDATA%\RiftSwitch\accounts.xml` | Sin contraseñas (alias, usuario, juego, PUUID) |
| Estadísticas | `%LOCALAPPDATA%\RiftSwitch\stats.xml` | Datos públicos del juego |

- Las sesiones equivalen a estar logueado: no compartas esa carpeta. Otro usuario u otra PC no pueden descifrarlas.
- Sin telemetría, sin servicios en segundo plano, sin arranque automático.
- Lo único que sale a internet es la descarga de íconos (solo el número del ícono) y, una vez, de los emblemas de liga.
- Eliminar una cuenta borra su contraseña y su sesión guardada; no toca tu cuenta de Riot.
- El portapapeles se limpia solo a los 12 s y se excluye del historial y de la nube de Windows.

## Compilar

Doble clic en **`compilar.cmd`** (cerrá Rift Switch antes, también desde la bandeja). Genera `RiftSwitch.exe` en la raíz con el compilador de .NET Framework que ya trae Windows (`csc.exe`), sin SDK ni paquetes. Las fuentes de `src\fonts` van embebidas en el ejecutable.

O desde PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File src\build.ps1
```

## Pruebas

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File src\test.ps1 -WorkDir <carpeta vacía>
```

Compila y corre 41 pruebas con datos ficticios: almacenamiento y credenciales, sesiones cifradas y restauración byte a byte, protección contra sesiones sin token, JSON de ingreso, lectura de PUUID, datos de LoL, portapapeles temporal, detección de partida en curso y verificación de la firma de Riot. Reemplaza el portapapeles unos 13 segundos.

## Estructura del código

```
compilar.cmd            Compilar con doble clic
src/
  Program.cs            Entrada, instancia única y --cuenta
  Switcher.cs           Motor del cambio: procesos de Riot, sesiones cifradas, API local, teclado simulado
  Storage.cs            accounts.xml y Administrador de credenciales
  WindowsIntegration.cs Detección y firma de Riot Client, partida en curso, portapapeles, accesos directos
  LeagueStats.cs        Lectura de nivel, rangos y partidas del cliente de LoL; caché de íconos
  Interface.cs          Ventana principal, diálogos y diseño adaptable
  AccountList.cs        Grilla de tarjetas de cuentas
  DetailPanel.cs        Detalle de la cuenta (ventana ancha)
  StatsPanel.cs         Pestaña Estadísticas
  Theme.cs              Paleta, fuentes, botones, animaciones
  Tests.cs.txt          Pruebas (se compilan aparte con test.ps1)
  fonts/                Fuentes embebidas (SIL OFL) y ensanchar-espacio.ps1
```

**Sobre las fuentes:** Plus Jakarta Sans, Space Mono y Newsreader tienen licencia SIL Open Font License (ver `src/fonts`) y van renombradas con el prefijo «RS». Las Jakarta tienen el espacio ensanchado a 240/1000 porque el dibujado de Windows (GDI) redondea cada letra a píxeles enteros y pegaba las palabras. Si se reemplazan las fuentes, hay que correr `src\fonts\ensanchar-espacio.ps1` de nuevo.

## Límites

- Las sesiones de Riot vencen cada tanto (o si cambiás la contraseña): Rift Switch vuelve a escribir la contraseña solo y guarda la sesión nueva.
- El teclado simulado depende del formulario de Riot (el campo de usuario con foco al abrir y la casilla a 6 Tab de la contraseña). Si Riot lo cambia, queda el asistente manual y hay que ajustar `TabsToStaySignedIn`.
- No funciona si Riot Client se abrió como administrador y Rift Switch no.
- Riot no aprueba ni prohíbe específicamente estos programas; sus términos restringen la automatización no autorizada. Rift Switch no toca el juego, no lee memoria ni inyecta nada: solo intercambia los archivos de sesión del cliente y escribe en su formulario. Usálo con tus propias cuentas.

## Cambios

### 2.1.0

- **Cambio de cuenta ~6 veces más rápido** (de ~41 s a ~7 s con sesión guardada). El teclado simulado ahora marca «Stay signed in», así que la sesión de cada cuenta se guarda desde el primer ingreso; antes nunca se guardaba y cada cambio volvía a escribir la contraseña y esperaba 20 s un token que no llegaba.
- Riot se cierra por su API local en vez de esperar 2,5 s a una ventana que se iba a la bandeja.
- Sin espera fija de 3 s cuando no hay sesión que comprobar; la sesión restaurada se comprueba cada 0,4 s.
- Arreglado el texto con palabras pegadas («Sinclasificar», «Entrarcon…»): espacio de Plus Jakarta ensanchado.
- Ventana angosta (el tamaño por defecto): las pestañas ya no tapan el título y el filtro de liga no se pisa con el orden.
- Seguridad: al cerrar el asistente, la contraseña copiada podía quedar en el portapapeles si otro programa lo tenía abierto en ese instante. Ahora se reintenta.

### 2.0.0

- Sesiones guardadas por cuenta, ingreso por API local y teclado simulado.
- Nivel, rangos, partidas, maestría e íconos de LoL; pestaña Estadísticas; ventana ancha con detalle.
- Rediseño con la identidad de flitzfa.com.ar.

### 1.0.0

- Asistente de ingreso: copiar usuario y contraseña con limpieza automática del portapapeles.
