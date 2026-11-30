<div align="center">

# The Dager Habit

**Un hábito de lectura que cuesta segundos: leé, contá lo que recordás y repasalo cuando toca. Una planta crece con vos.**

<img src="docs/media/hoy.png" alt="Pantalla Hoy con el botón para repasar, una lámina de la planta y el calendario con sellos" width="300">

[![Versión](https://img.shields.io/github/v/release/matiasdante/dager-habit?style=flat-square)](https://github.com/matiasdante/dager-habit/releases)
[![CI](https://github.com/matiasdante/dager-habit/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/matiasdante/dager-habit/actions/workflows/ci.yml?query=branch%3Amain)
[![Licencia MIT](https://img.shields.io/badge/licencia-MIT-f4c430?style=flat-square)](LICENSE)

[Inicio rápido](#inicio-rápido) | [Cómo funciona](#cómo-funciona) | [Acceso y avisos](#acceso-y-avisos) | [Preguntas frecuentes](#preguntas-frecuentes) | [Contribuir](CONTRIBUTING.md) | [Cambios](CHANGELOG.md)

</div>

## Inicio rápido

Con Docker Compose 2.24 o posterior, ejecutá esto desde la raíz del repositorio:

```sh
docker compose up --build --wait
```

Abrí [http://localhost:8080](http://localhost:8080). Si el puerto está ocupado, definí `HABIT_PORT` en un archivo `.env` en la raíz. Para apagarla, ejecutá `docker compose down`; tus datos quedan en el volumen `data`.

No necesita claves ni cuentas. Es una app para vos y tu servidor: una sola base SQLite, sin servicios de terceros más que la búsqueda de libros.

## Cómo funciona

1. **Agregá un libro** en **Biblioteca**: buscá por título, autor o ISBN, o escaneá el código de barras de la contratapa. Los datos (páginas, año, portada) se completan solos desde fuentes públicas. Si no aparece, "Agregar igual" lo guarda con el título y la app sigue buscándolo después.
2. **Leé** 10 o 15 minutos, o lo que quieras. Durante el temporizador podés activar música ambiente. Al terminar, escribí o dictá con el micrófono del teclado lo que recordás, sin mirar el libro. Eso es el **volcado**, y es lo único que tenés que cargar.
3. **Repasá** cuando toca. A los 2 días la app te pregunta qué recordás de lo que leíste; después de intentarlo ves tu volcado y elegís **Lo recordaba** o **Me costó**. Los repasos siguen a los 3, 5 y 7 días; si te costó, se repite al día siguiente.
4. **Cuidá tu planta.** Cada día que hacés un repaso o un volcado, crece: semilla, brote, planta joven, adulta y en flor (1, 3, 7, 14 y 30 días cumplidos). Un día sin cumplir la marchita un nivel durante cuatro días; tres días cumplidos seguidos la recuperan. Si pasan cinco, la planta termina su vida, queda guardada como una marca y tu próximo día cumplido planta una semilla nueva. No hay castigo: es un reinicio.
5. **Pausá** cuando viajás o te enfermás. Los días pausados y los días sin nada para hacer (sin repasos ni libro en curso) no cuentan ni marchitan.

La web es una PWA en Angular 22 que podés instalar desde el navegador. La API en ASP.NET Core 10 la sirve y guarda todo en SQLite. Cada acción registra la hora a la que la hacés, para poder sugerir mejores horarios más adelante.

## Acceso y avisos

**Contraseña y segundo factor.** Al inicio la app está abierta: cualquiera que llegue a su dirección ve tus datos, y **Ajustes** te lo avisa si entrás desde otra dirección. Para cerrarla, activá el acceso en **Ajustes**: elegís usuario y contraseña (10 caracteres o más) y conservás tus datos. Podés sumar un segundo factor con Bitwarden, Google Authenticator u otra app de códigos: ingresás la clave que te muestra la app y guardás los diez códigos de recuperación. La administración puede crear más personas, cada una con sus propios datos.

Si perdés el acceso, restablecelo desde el servidor, sin correo:

```sh
docker compose exec app dotnet Habit.Api.dll reset-password <usuario>
```

Genera una contraseña nueva, quita el segundo factor y cierra las sesiones.

**Recordatorios.** Un aviso por día a la hora que elijas, solo si hay algo para hacer y todavía no cumpliste el día: "Tenés 2 repasos" o "¿10 minutos de lectura?". Se activan en **Ajustes**.

**HTTPS.** Los avisos y el ingreso fuera de tu equipo necesitan HTTPS. Publicá la app detrás de un servidor web o proxy inverso con un certificado que tu navegador acepte, o entrá por una VPN que te lo ofrezca. Un certificado autofirmado no alcanza en la mayoría de los celulares para recibir avisos. Si el proxy termina el HTTPS, tiene que enviar `X-Forwarded-Proto`. Sin HTTPS, la contraseña viaja sin cifrar y la app te lo avisa.

## Configuración

Todo es opcional. Copiá [habit-api/.env.example](habit-api/.env.example) a `.env` en la raíz.

| Variable | Para qué sirve |
| --- | --- |
| `HABIT_PORT` | Puerto del equipo donde se publica la app (8080 por defecto). |
| `OPENLIBRARY_CONTACT` | Un contacto tuyo que Open Library recibe en cada consulta, como pide su política. |
| `GOOGLE_BOOKS_API_KEY` | Suma Google Books como fuente de datos de libros. Sin clave, Google rechaza las consultas, así que no se usa. |
| `VAPID_SUBJECT` | Identifica al servidor ante los servicios de avisos. Por defecto, este proyecto. |

Los libros se buscan en Open Library y, si configurás la clave, en Google Books. Cada dato que falta se completa con la siguiente fuente. Las portadas se bajan de a una, con un tope de tamaño, y quedan en tu volumen.

## Preguntas frecuentes

**¿Dónde quedan mis datos?** En la base SQLite del volumen `data` (`habit.db`), junto con las portadas y las claves que cifran el segundo factor. Respaldá esa carpeta entera: sin las claves, el segundo factor deja de poder leerse.

**¿Vengo de la versión anterior?** Exportá el respaldo desde ella e importalo en **Ajustes**, sección *Respaldo de la versión anterior*. Traemos tus libros y tus sesiones cerradas, con el volcado y las preguntas del examen. Los repasos arrancan de nuevo, repartidos en la próxima semana. La IA, NotebookLM y el token de la app ya no existen.

**¿Puedo usarla sin conexión?** Podés abrirla instalada, pero registrar sesiones y repasos necesita el servidor.

**¿Funciona el escaneo en mi celular?** Usa el lector de códigos del navegador. Si el tuyo no lo ofrece, la app lo avisa y podés escribir el ISBN en el buscador.

**¿Se envían mis datos a algún lado?** Solo se consulta el catálogo de libros con el título o ISBN que buscás y, si activás los avisos, el servicio de notificaciones de tu navegador recibe el aviso cifrado.

## Desarrollo

La [guía de contribución](CONTRIBUTING.md) explica cómo correr la web y la API por separado, probar cambios y abrir un PR. El modelo de datos está en [docs/database.md](docs/database.md) y la guía de la API en [habit-api/README.md](habit-api/README.md). El proyecto usa la [licencia MIT](LICENSE).

El proyecto toma como punto de partida las ideas de Dot Dager sobre lectura y estudio. [Cómo recordar todo lo que leés](https://www.youtube.com/watch?v=6Xij6NcnqLc)
