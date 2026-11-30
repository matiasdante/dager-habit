# Historial de cambios

## [1.3.0] - 2026-11-30

- Ajustes por secciones con menú lateral en escritorio y tarjetas en celular.
- El volcado conserva el texto y la página en un borrador de este dispositivo. Los errores de Ajustes se muestran junto al campo que hay que corregir.
- En Android, el teclado deja desplazarse por el ingreso y el selector de servidor se abre en una ficha con el diseño de The Dager Habit.

## [1.2.0] - 2026-11-30

- Temporizadores de 15 y 30 minutos. En modo Libre, una hora con volcado duplica el crecimiento y más de dos horas también da un abono.
- Hasta tres abonos que protegen la planta automáticamente cuando faltás un día.
- El sello y el riego tienen efectos de sonido opcionales. La regadera vierte tres chorros y muestra el crecimiento al cierre del día.

## [1.1.0] - 2026-11-29

- App Android con CapacitorJS. Elegí tu instancia HTTPS desde **Servidor** en el ingreso y guardá la dirección para la próxima vez. El APK firmado se descarga desde GitHub Releases.
- Ingreso obligatorio. En instalaciones nuevas, configurá la contraseña de `admin` desde `localhost` para habilitar el acceso. Las instalaciones que ya tenían contraseña conservan sus credenciales.
- La administración puede crear cuentas separadas desde **Ajustes > Acceso > Personas**, confirmando su contraseña.

## [1.0.0] - 2026-11-28

Rediseño completo: de una app que vivía en el navegador a un monolito propio (ASP.NET Core 10, SQLite y Angular 22) que registra una sesión en segundos.

### Para usar

- **Volcado libre.** Después de leer, escribís o dictás lo que recordás. Se terminó armar preguntas y exámenes a mano.
- **Repasos que se autocalifican.** A los 2, 3, 5 y 7 días respondés "Lo recordaba" o "Me costó"; si costó, se repite al día siguiente.
- **Una planta.** Crece con cada día cumplido, se marchita durante cuatro días y, si pasan cinco, queda registrada como una vida y arranca una semilla nueva. Pausas para viajes y enfermedades; los días sin nada para hacer no cuentan.
- **Libros con datos automáticos.** Búsqueda por título, autor o ISBN en Open Library (y Google Books con clave), escaneo del código de barras y reintento en segundo plano para los libros sin datos.
- **Recordatorios** diarios a la hora elegida, solo si hay algo para hacer. Requieren HTTPS.
- **Acceso opcional** con contraseña y segundo factor (Bitwarden, Google Authenticator), códigos de recuperación, varias personas con sus datos separados y recuperación por línea de comandos.
- **Importador** del respaldo de la versión anterior.
- Nueva identidad visual, la ficha de préstamo, pensada para el celular y con movimiento reducido respetado.

### Cambios incompatibles

- Los datos ya no viven en el navegador: se guardan en la base SQLite del volumen `data`. Importá tu respaldo anterior desde **Ajustes**.
- Se quitan la evaluación con IA y sus ocho proveedores, NotebookLM, el token de la app, el cupo diario, el XP y las seis pantallas anteriores. Las variables `HABIT_API_TOKEN`, `HABIT_DAILY_LIMIT`, `HABIT_QUOTA_PATH` y las de los proveedores ya no se leen.
- El límite de pedidos por minuto sube de 30 a 240.

### Para quien desarrolla

- Proyecto de pruebas `habit-api.Tests` con xUnit (más de 90 pruebas) y pruebas de navegador en Chromium a 390 px.
- Dependencias nuevas: `WebPush`, las fuentes Courier Prime y Archivo, y EF Core con SQLite.

## [0.2.0] - 2026-11-21

### Biblioteca y estudio

- Buscá por título, autor o capítulo en tu colección, incluso sin conexión. El buscador admite palabras incompletas y tildes opcionales, y muestra los libros abiertos recientemente.
- Elegí una edición de Open Library por idioma, año o cantidad de páginas. Podés pegar un ISBN con espacios o guiones y abrir la ficha si la edición ya está guardada.
- Guardá la última página leída o marcá un capítulo como leído desde la colección. Podés editar la ficha y archivar libros conservando sus notas y sesiones.
- Consultá en **Hoy** los repasos pendientes y los próximos siete días. Las respuestas en curso se guardan al cambiar de pregunta o recargar.
- Pausá el temporizador y retomá con el tiempo que quedaba, incluso después de recargar.

### Respaldos

- Restaurá respaldos de más de 10 MB. Antes de confirmar, podés ver cuántos libros, sesiones y repasos trae el archivo y descargar una copia de tus datos actuales.

### Interfaz y calidad

- Transiciones en la biblioteca y el estudio que respetan la preferencia de movimiento reducido. La navegación conserva el foco y evita repetir las transiciones al volver con el historial.
- Precarga de las fuentes para el texto en español y reserva del espacio de la barra de desplazamiento para estabilizar la carga.
- Pruebas automatizadas en Chromium para el estudio offline, la restauración, el uso simultáneo en dos pestañas y las fallas del catálogo y la evaluación con IA.

## [0.1.0] - 2026-11-21

Primera versión de The Dager Habit.

- Biblioteca con búsqueda en Open Library, carga manual, secciones y progreso de lectura por libro.
- Sesiones guiadas de 10 o 15 minutos con preguntas previas, temporizador, volcado de memoria y examen.
- Repasos espaciados, racha de estudio y recordatorios exportables al calendario.
- App web instalable con datos locales y respaldo importable y exportable.
- Evaluaciones opcionales con IA, descarga de resúmenes y sincronización opcional con NotebookLM Enterprise.
- Arranque con Docker Compose, CI en GitHub Actions y licencia MIT.

[1.3.0]: https://github.com/matiasdante/dager-habit/releases/tag/v1.3.0
[1.2.0]: https://github.com/matiasdante/dager-habit/releases/tag/v1.2.0
[1.1.0]: https://github.com/matiasdante/dager-habit/releases/tag/v1.1.0
[1.0.0]: https://github.com/matiasdante/dager-habit/releases/tag/v1.0.0
[0.2.0]: https://github.com/matiasdante/dager-habit/releases/tag/v0.2.0
[0.1.0]: https://github.com/matiasdante/dager-habit/releases/tag/v0.1.0
