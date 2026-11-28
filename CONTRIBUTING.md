# Contribuir a The Dager Habit

Buscá primero si el problema o la idea ya tiene una [incidencia](https://github.com/matiasdante/dager-habit/issues). En un reporte de error incluí los pasos, lo que esperabas y lo que ocurrió. Usá datos de ejemplo y quitá claves, tokens y datos personales de capturas y registros.

## Preparar el entorno

1. Hacé un fork, clonalo y creá una rama como `fix/avance-de-lectura` desde `main`.
2. Con Node.js 26, ejecutá `npm ci` y `npm start` en `habit-web`. La web abre en [http://localhost:4200](http://localhost:4200).
3. Con el SDK de .NET 10, ejecutá `dotnet run --no-launch-profile --urls http://127.0.0.1:5080` en `habit-api`. Angular redirige las llamadas a la API a ese puerto. La [guía de la API](habit-api/README.md) lista las variables y los endpoints.

## Verificar y abrir un PR

1. Ejecutá `dotnet test habit-api.Tests` desde la raíz y `npm run build` en `habit-web`. Desde la raíz, `docker compose up --build --wait` compila ambos componentes y levanta el contenedor.
2. Si cambiaste un flujo de la interfaz, corré las pruebas de navegador: `dotnet build habit-api`, después `npm ci`, `npm run build`, `npx playwright install chromium` y `npm run test:browser` en `habit-web`. Las pruebas levantan la API en un puerto local libre con una base nueva y simulan Open Library.
3. Si tocás el modelo de datos, generá la migración con `dotnet ef migrations add <Nombre>` en `habit-api` y actualizá [docs/database.md](docs/database.md).
4. Abrí un PR hacia `main` con un cambio acotado. Contá qué problema resuelve, cómo lo verificaste y enlazá la incidencia si corresponde. Para cambios visuales, adjuntá una captura en 390 px.

Usá mensajes de commit como `fix: corrijo el cálculo del avance` y actualizá la documentación cuando cambie la forma de usar la app.

## Criterios para flujos críticos

- Repasos y días. Las fechas se calculan en la zona horaria de la persona, no en la del servidor. Probá con un reloj controlado (`TimeProvider`), nunca con la fecha real.
- Planta. Es una función pura sobre los días cerrados: cualquier regla nueva necesita su caso en `PlantTests`.
- Datos de cada persona. Toda tabla con datos personales lleva `UserId` y el filtro global de `HabitDb`. Un endpoint nuevo no usa `Find`, que saltea el filtro.
- Acceso. Los endpoints que cambian datos exigen la cabecera `X-Habit-Request`. Cualquier cambio en el ingreso, el segundo factor o las sesiones necesita pruebas de bloqueo y de rechazo.
- Interfaz. Para los flujos que cambies, verificá navegación por teclado, foco visible, objetivos de 44 px o más y el resultado en 390 px. Si cambia el arranque o la API, verificá también [el estado del contenedor](http://localhost:8080/health).
