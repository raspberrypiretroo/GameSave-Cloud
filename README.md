# GameSave Cloud — Windows 0.1.1

Aplicación independiente de EmuSync. Biblioteca, búsqueda de guardados con Ludusavi,
carátulas Steam/SteamGridDB, sincronización de carpetas por Dropbox y actualizaciones.

## Primer arranque

Extrae el ZIP a una carpeta propia con permisos de escritura. Ejecuta
`GameSaveCloud.exe`. Requiere .NET Desktop Runtime 9 (x64).
Los datos están en `%LOCALAPPDATA%\GameSaveCloud`; no usa la configuración ni la API de EmuSync.

### Dropbox (una vez)

1. En [Dropbox Developers](https://www.dropbox.com/developers/apps), crea una app **Scoped access / App folder**. No elijas Full Dropbox.
2. En Permissions, autoriza `account_info.read`, `files.metadata.read`, `files.content.read`, `files.content.write`; guarda.
3. En Settings copia solo **App key**. No necesitas App secret.
4. En GameSave Cloud > Ajustes pega la App key, pulsa Autorizar, inicia sesión y autoriza. Copia el código que Dropbox muestra y pulsa Conectar. El refresh token se protege mediante DPAPI de Windows. La app no guarda tu contraseña.
5. Usa la misma cuenta y App key en cada dispositivo. No publiques los tokens ni las claves privadas. Dropbox crea su propia carpeta de aplicación, separada de EmuSync.

### Añadir juego

Descarga Ludusavi en Partidas, busca el juego o regístralo manualmente.
Selecciona el ejecutable real, busca rutas y abre la candidata para comprobarla.
Selecciona únicamente la carpeta dedicada al guardado. Se almacenan **todos** los
archivos que contiene, también subcarpetas; no selecciones AppData, Documentos completos,
el directorio del juego o carpetas con información no relacionada.
Las rutas de cada dispositivo se registran por separado en Dropbox (solo dentro de la
cuenta y carpeta de aplicación).

La primera sincronización de dos carpetas distintas con contenido pide decidir manualmente.
Si ambas están vacías, el botón Jugar permite la primera sesión.
Los ejecutables directos se sincronizan automáticamente al finalizar normalmente.
Para lanzadores que delegan en otro proceso, marca la casilla de lanzador y confirma
que el juego ha terminado. Si el ejecutable finaliza rápidamente o falla, también se pregunta.

## Seguridad de la beta

- Comparación SHA-256 del contenido, no solo fechas. Revisiones Dropbox condicionales (CAS).
- Nunca se sube una carpeta vacía ni se sobrescribe automáticamente un conflicto.
- Copias ZIP locales en Backups antes de restaurar/subir. La restauración conserva además
  la carpeta anterior como hermano oculto por nombre `.gamesave-previous-...`.
  No se eliminan automáticamente estas copias; revisa espacio disponible.
- Límite por copia: 120 MiB y 10.000 archivos; no se siguen enlaces ni se aceptan rutas peligrosas.
- Si no hay conexión, se cancela el inicio sincronizado para evitar jugar sobre una copia antigua.
- No sustituye aún el cliente SteamOS/Decky. No sincronizar el mismo juego simultáneamente
  con EmuSync; prueba primero una carpeta de ejemplo y conserva tus backups originales.
- La App key de SteamGridDB se guarda localmente, sin publicarla. Las credenciales de Dropbox no
  se incluyen en el código ni en el paquete.

## Actualizaciones

Ajustes > Buscar actualizaciones. El actualizador consulta únicamente
`raspberrypiretroo/GameSave-Cloud`, exige SHA-256 del asset e instala solo los cuatro archivos del programa,
con rollback si falla la sustitución.

## Pruebas y compilación

`dotnet build GameSaveCloud.csproj -c Release`. Las pruebas internas requieren
`GAMESAVECLOUD_TEST_ROOT` apuntando a una carpeta de prueba separada:
`--self-test resultado.txt`, `--update-check-test resultado.txt`, `--ui-check carpeta`.
Las pruebas usan Dropbox simulado; la conexión real debe verificarse con una cuenta autorizada.

La base de datos de Ludusavi se descarga del repositorio de mtkennerly/ludusavi-manifest.
No se incluye una copia de la base ni carátulas de terceros.

## Novedades 0.1.1
- Inicio con fondo panorámico, carátulas grandes e indicadores de sincronización.
- Selector SteamGridDB desde Inicio o Partidas: carátulas verticales, fondos e importación local.
- Ajustes: enlace a la clave API y comprobación de credenciales; se conserva en la configuración local durante las actualizaciones.
- Copiar ruta de guardado y abrir carpeta desde Partidas.
- El formato de partidas y las credenciales de Dropbox no cambian.
