# Dager Habit API

ASP.NET Core 10 sirve la PWA y guarda todo en SQLite con EF Core. Las migraciones corren al arrancar. El modelo está en [docs/database.md](../docs/database.md).

## Prueba local

1. Desde `habit-web`, con Node 26: `npm ci` y `npm run build`.
2. Desde `habit-api`:

   ```powershell
   $env:HABIT_WEB_ROOT = (Resolve-Path ../habit-web/dist/habit-web/browser).Path
   dotnet run --no-launch-profile --urls http://127.0.0.1:5080
   ```

3. Abrí `http://127.0.0.1:5080/`. En una base nueva, ingresá como `admin` con la contraseña vacía y elegí una antes de acceder a los datos.

Para desarrollar la interfaz, `npm start` ejecuta Angular en el puerto 4200 y redirige `/api/` a `127.0.0.1:5080`. Las pruebas están en `habit-api.Tests`: `dotnet test habit-api.Tests`.

## Variables de entorno

| Variable | Qué hace |
| --- | --- |
| `HABIT_DATA_DIR` | Carpeta de `habit.db`, `covers/` y `keys/`. En Docker es el volumen `/app/data`. |
| `HABIT_WEB_ROOT` | Carpeta con la web compilada. |
| `OPENLIBRARY_CONTACT` | Contacto que se envía a Open Library. |
| `GOOGLE_BOOKS_API_KEY` | Suma Google Books como fuente de libros. |
| `VAPID_SUBJECT` | Asunto de las claves VAPID (`mailto:` o `https:`). |

## Endpoints

Todo pedido que cambia datos lleva la cabecera `X-Habit-Request: 1`. Las rutas de datos bajo `/api` exigen la cookie de sesión. `GET /api/auth` informa el estado del acceso. El primer `POST /api/auth/login` de `admin` con contraseña vacía, desde la dirección local directa, devuelve `requires: "password"` y una cookie de configuración de cinco minutos. `POST /api/auth/bootstrap` recibe `password` y emite una sesión una vez elegida la contraseña. El alta por `POST /api/users` requiere una sesión administradora y los campos `username`, `password` y `adminPassword`.

| Ruta | Para qué |
| --- | --- |
| `GET /health` | Estado del servicio. |
| `GET /api/me`, `PUT /api/me/time-zone`, `PUT /api/me/reminder` | Persona actual, zona horaria y hora del aviso. |
| `GET /api/books/search?q=`, `GET/POST /api/books`, `PATCH /api/books/{id}`, `GET /api/books/{id}/cover` | Biblioteca y datos de libros. |
| `POST /api/sessions`, `POST /api/sessions/{id}/stop-reading`, `POST /api/sessions/{id}/finish`, `GET /api/sessions/{id}` | Sesión de lectura y volcado. En modo libre, `stop-reading` fija en el servidor el fin de la lectura. |
| `GET /api/reviews`, `POST /api/sessions/{id}/review` | Repasos que vencen y respuesta (`remembered`). |
| `GET /api/plant`, `GET/POST /api/pauses`, `DELETE /api/pauses/{id}` | Planta y pausas. |
| `GET /api/auth`, `POST /api/auth/{login,bootstrap,logout,password}`, `POST /api/auth/totp/{setup,confirm,disable}`, `GET/POST /api/users` | Ingreso, contraseña inicial, segundo factor y personas. |
| `GET /api/push/key`, `POST /api/push/{subscribe,unsubscribe,test}` | Avisos. |
| `POST /api/import` | Importa el respaldo de la versión anterior (hasta 5 MB). |

## Comandos de mantenimiento

```sh
dotnet Habit.Api.dll reset-password <usuario>
```

Genera una contraseña nueva, quita el segundo factor y cierra las sesiones. En Docker: `docker compose exec app dotnet Habit.Api.dll reset-password <usuario>`.

## Agregar una fuente de libros

Implementá `IBookSource` (`SearchAsync` y `ByIsbnAsync`) y registrala en `Program.cs` como `IBookSource`. La búsqueda las consulta a todas a la vez, con un tope de 8 segundos por fuente, y completa los datos que falten con las que sigan.
