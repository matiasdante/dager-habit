<div align="center">

# The Dager Habit (tdah)

**Un hábito de lectura que cuesta segundos: leé, contá lo que recordás y repasalo cuando toca. Una planta crece con vos.**

<img src="docs/media/showcase-desktop.gif" alt="Demostración de escritorio: agregá un libro, guardá un volcado y regá tu planta" width="896">

[También disponible en Android](#android)

[![Versión](https://img.shields.io/github/v/release/matiasdante/dager-habit?style=flat-square)](https://github.com/matiasdante/dager-habit/releases)
[![CI](https://github.com/matiasdante/dager-habit/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/matiasdante/dager-habit/actions/workflows/ci.yml?query=branch%3Amain)
[![Licencia MIT](https://img.shields.io/badge/licencia-MIT-f4c430?style=flat-square)](LICENSE)

[Inicio rápido](#inicio-rápido) | [Android](#android) | [Cómo funciona](#cómo-funciona) | [Repaso con IA](#repaso-con-ia) | [Acceso y avisos](#acceso-y-avisos) | [Preguntas frecuentes](#preguntas-frecuentes) | [Contribuir](CONTRIBUTING.md) | [Cambios](CHANGELOG.md)

</div>

## Inicio rápido

Con Docker Compose 2.24 o posterior, ejecutá esto desde la raíz del repositorio:

```sh
docker compose up --build --wait
```

Abrí [http://localhost:8080](http://localhost:8080). Si el puerto está ocupado, definí `HABIT_PORT` en un archivo `.env` en la raíz. Para apagarla, ejecutá `docker compose down`; tus datos quedan en el volumen `data`.

En una instalación nueva, entrá desde esa dirección con el usuario `admin` y dejá la contraseña vacía. Elegí una contraseña de al menos 10 caracteres para abrir la app. Si actualizás una instalación que ya tenía una contraseña, usá tus credenciales actuales.

Las cuentas son locales y los datos se guardan en SQLite en tu servidor.

## Android

1. Descargá `the-dager-habit.apk` desde [GitHub Releases](https://github.com/matiasdante/dager-habit/releases/latest) e instalalo en Android 7 o posterior.
2. En la app, desplegá **Servidor**, ingresá la URL HTTPS de tu instancia (por ejemplo, `https://thedagerhabit.matutev.com.ar`) y tocá **Conectar**. Usá la URL raíz y un certificado que Android acepte.
3. Iniciá sesión con tu cuenta. La URL queda guardada en el teléfono. Si querés cambiarla, cerrá sesión y volvé a abrir **Servidor** en la pantalla de ingreso.

El APK usa CapacitorJS 8 y muestra la misma web de tu servidor. Si el WebView de tu teléfono no ofrece escaneo, podés escribir el ISBN. Para recibir recordatorios web, usá la PWA en un navegador compatible.

## Cómo funciona

1. **Agregá un libro** en **Biblioteca**: buscá por título, autor o ISBN, o escaneá el código de barras de la contratapa. Los datos (páginas, año, portada) se completan solos desde fuentes públicas. Si no aparece, "Agregar igual" lo guarda con el título y la app sigue buscándolo después.
2. **Leé** con un temporizador de 15 o 30 minutos, o en modo **Libre**. Durante la lectura podés activar música ambiente. Al terminar, escribí o dictá con el micrófono del teclado lo que recordás, sin mirar el libro. Eso es el **volcado**.
3. **Repasá** cuando toca. A los 2 días la app te pregunta qué recordás de lo que leíste; después de intentarlo ves tu volcado y elegís **Lo recordaba** o **Me costó**. Los repasos siguen a los 3, 5 y 7 días; si te costó, se repite al día siguiente.
4. **Cuidá tu planta.** Cada día con repaso o volcado suma crecimiento. Las etapas normales son semilla, brote, planta joven, adulta y en flor (1, 3, 7, 14 y 30 días de crecimiento). Si el primer día suma dos con el bonus, la planta nace como brote. Una falta marchita la planta un nivel. Tres días de actividad la recuperan y la quinta falta sin protección cierra esa vida.
5. **Pausá** cuando viajás o te enfermás. Los días pausados y los días sin nada para hacer (sin repasos ni libro en curso) no cuentan ni marchitan.

En **Libre**, la app mide el tiempo entre **Empezar** y **Terminé de leer**. Con una hora o más y un volcado guardado, ese día suma dos días de crecimiento. Más de dos horas también te da un abono. Podés ganar cada recompensa una vez por día y guardar hasta tres abonos. Cuando faltás un día que marchitaría la planta, se usa un abono automáticamente. En **Hoy** podés ver cuántos quedan.

La web es una PWA en Angular 22 que podés instalar desde el navegador. La API en ASP.NET Core 10 la sirve y guarda todo en SQLite. Cada acción registra la hora a la que la hacés, para poder sugerir mejores horarios más adelante.

## Repaso con IA

Entrá en **Ajustes → Repaso con IA**, elegí el proveedor e ingresá el identificador del modelo y su clave de API, si la pide. Podés usar Gemini, ChatGPT (OpenAI), Claude, OpenRouter, OpenCode Console, Groq, Ollama, LM Studio u otro proveedor compatible con Chat Completions de OpenAI. En OpenCode usá un modelo pago de Chat Completions disponible para clientes externos. [API de OpenCode](https://opencode.ai/docs/console/api/inference/)

Después de activar el repaso y guardar algún volcado, aparecen hasta tres preguntas de opción múltiple al empezar a leer. Se hace una vez por día según tu zona horaria. Podés omitirlo y continuar a la lectura en cualquier momento. Los repasos espaciados del calendario siguen su propio ritmo.

El temporizador da 30 segundos por pregunta. En los últimos segundos el tic se acelera. Al vencer, la campana marca el cierre y se muestra la opción correcta con su explicación. Podés desactivar el límite en **Repaso con IA** y silenciar los efectos en **Avisos y sonido**.

La configuración es por cuenta y empieza desactivada. La clave se guarda cifrada en tu servidor. Para generar las preguntas, el proveedor recibe fragmentos de hasta tres volcados recientes y puede cobrar según tu cuenta. Podés borrar la configuración, la clave y el repaso guardado desde el mismo ajuste.

Para Ollama, LM Studio u otro endpoint compatible, agregá su origen a `HABIT_AI_ORIGINS` en el `.env` del servidor y volvé a levantar el contenedor. El origen incluye esquema, host y puerto. Por ejemplo, `HABIT_AI_ORIGINS=http://ollama:11434,https://modelos.ejemplo.com`. En Ajustes ingresá la base completa, por ejemplo `http://ollama:11434/v1`. La dirección tiene que ser accesible desde el contenedor de The Dager Habit.

## Acceso y avisos

**Cuentas y segundo factor.** La app siempre requiere iniciar sesión. En **Ajustes > Cuenta y acceso > Personas**, la administración puede crear cuentas con sus propios datos. Para confirmar el alta se pide la contraseña de la cuenta administradora. También podés activar un segundo factor con Bitwarden, Google Authenticator u otra app de códigos. Guardá los diez códigos de recuperación que muestra la app.

Si perdés el acceso, restablecelo desde el servidor, sin correo:

```sh
docker compose exec app dotnet Habit.Api.dll reset-password <usuario>
```

Genera una contraseña nueva, quita el segundo factor y cierra las sesiones.

**Recordatorios.** En **Ajustes > Avisos y sonido** elegí la hora local del primer aviso, hasta dos repeticiones y un intervalo de 30 minutos, 1 hora o 2 horas. La app solo avisa si hay algo pendiente. Cuando guardás la lectura o completás un repaso, se frenan los avisos de ese día. Desde ahí también podés desactivarlos. Para ver mensajes como «🌱 ¿Un rato para leer?» en Android, instalá la PWA desde un navegador compatible y activá **Recibir en este dispositivo**.

**HTTPS.** Configurá la contraseña inicial desde `localhost` antes de entrar por un proxy. Mantené el puerto del contenedor publicado en loopback. Si usás un proxy inverso, conservá el host público y enviá `X-Forwarded-Proto`. Usá un certificado que tu navegador acepte para proteger el ingreso y recibir avisos fuera de tu equipo.

## Configuración

Todo es opcional. Copiá [habit-api/.env.example](habit-api/.env.example) a `.env` en la raíz.

| Variable | Para qué sirve |
| --- | --- |
| `HABIT_PORT` | Puerto del equipo donde se publica la app (8080 por defecto). |
| `OPENLIBRARY_CONTACT` | Un contacto tuyo que Open Library recibe en cada consulta, como pide su política. |
| `GOOGLE_BOOKS_API_KEY` | Suma Google Books como fuente de datos de libros. Sin clave, Google rechaza las consultas, así que no se usa. |
| `VAPID_SUBJECT` | Identifica al servidor ante los servicios de avisos. Por defecto, este proyecto. |
| `HABIT_AI_ORIGINS` | Orígenes de IA personalizados autorizados, separados por comas. |

Los libros se buscan en Open Library y, si configurás la clave, en Google Books. Cada dato que falta se completa con la siguiente fuente. Las portadas se bajan de a una, con un tope de tamaño, y quedan en tu volumen.

## Preguntas frecuentes

**¿Dónde quedan mis datos?** En `habit.db`, la base SQLite del volumen `data`. Desde **Ajustes > Datos y respaldo**, la administración puede descargar esa base en un archivo `.sqlite` o programar una copia diaria o semanal. Los horarios automáticos usan UTC. El servidor mantiene la última copia en `backups/automatic.sqlite`, dentro del mismo volumen.

**¿Cómo recupero una copia SQLite?** Detené la app y mové `habit.db` a un lugar seguro, junto con `habit.db-wal` y `habit.db-shm` si existen. Usá la copia como `habit.db` en el directorio de datos y volvé a levantar la app. Conservá `keys/` para mantener el segundo factor, los avisos y las claves de IA, y `covers/` para las portadas descargadas. El archivo SQLite incluye los datos de todas las cuentas del servidor. Guardalo en un lugar privado y fuera del volumen si querés cubrir la pérdida del disco.

**¿Vengo de la versión anterior?** Exportá el respaldo desde ella e importalo en **Ajustes**, sección *Respaldo de la versión anterior*. Traemos tus libros y tus sesiones cerradas, con el volcado y las preguntas del examen. Los repasos arrancan de nuevo, repartidos en la próxima semana.

**¿Puedo usarla sin conexión?** Podés abrirla instalada, pero registrar sesiones y repasos necesita el servidor.

**¿Dónde queda un volcado a medio escribir?** El texto y la página quedan en un borrador de este navegador o del APK para tu cuenta. Usá **Retomar volcado** en Hoy para volver. Al sellarlo o descartarlo se borra el borrador del dispositivo.

**¿Funciona el escaneo en mi celular?** Usa el lector de códigos del navegador. Si el tuyo no lo ofrece, la app lo avisa y podés escribir el ISBN en el buscador.

**¿Se envían mis datos a algún lado?** El catálogo recibe el título o ISBN que buscás. Si activás los avisos, el servicio de notificaciones recibe el aviso cifrado. Si activás el repaso con IA, tu proveedor recibe los fragmentos de los volcados para generar las preguntas.

## Desarrollo

La [guía de contribución](CONTRIBUTING.md) explica cómo correr la web y la API por separado, probar cambios y abrir un PR. El modelo de datos está en [docs/database.md](docs/database.md) y la guía de la API en [habit-api/README.md](habit-api/README.md). El proyecto usa la [licencia MIT](LICENSE).

Para compilar Android, instalá Node.js 26, JDK 21 y Android SDK 36. Desde la raíz del repositorio:

```sh
cd habit-android
npm ci
npm run sync
cd android
./gradlew :app:testDebugUnitTest :app:assembleDebug
```

En Windows, usá `gradlew.bat`. El APK de desarrollo queda en `habit-android/android/app/build/outputs/apk/debug/`. GitHub Actions compila Android en cada PR. Al subir un tag `vX.Y.Z`, firma el APK con `ANDROID_KEYSTORE_B64` (PKCS#12 en base64 con alias `dager-habit`) y `ANDROID_KEYSTORE_PASSWORD`, verifica la firma y publica el APK y su SHA-256 en Releases.

El proyecto toma como punto de partida las ideas de Dot Dager sobre lectura y estudio. [Cómo recordar todo lo que leés](https://www.youtube.com/watch?v=6Xij6NcnqLc)
