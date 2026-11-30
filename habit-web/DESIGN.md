# The Dager Habit

## Mundo visual

Ficha de préstamo en modo **Operate**. La cabecera verde enmarca una ficha clara para la próxima acción, cartulina manila para las fechas y una lámina botánica para la planta. El wordmark, los encabezados, las fechas y los sellos usan Courier Prime. Archivo se usa en el texto de lectura y los controles.

Hoy, Biblioteca y Ajustes usan el mismo ancho de contenido, encabezado sobre fondo verde y escala de Courier Prime. Las fichas usan la misma base de papel, radio y espaciado. En Hoy, la fecha y la acción aparecen antes de la planta y el calendario. En pantallas anchas, la planta queda al lado de la ficha del día. En móvil, la navegación queda abajo con espacio reservado para la zona segura. Se retira durante Leer y Repaso para evitar salidas accidentales. Los enlaces admiten acceso directo a Hoy, Biblioteca y Ajustes.

En Ajustes, el índice lateral de escritorio deja a la vista las cinco secciones. En móvil, las categorías son tarjetas de entrada y cada sección tiene un enlace de vuelta al índice. Los campos muestran su error debajo del control, con foco en el primero que hay que corregir. El selector de servidor de Android usa la misma paleta de papel, tinta y verde, con una ficha desplazable para editar la URL.

El repaso diario de memoria usa una ficha manila para la pregunta y cuatro opciones de papel con controles de radio. La barra de tiempo se agota durante 30 segundos y muestra los segundos restantes. Con movimiento reducido avanza por pasos. El tic se acelera al final. Una campana y un aviso textual marcan el vencimiento. Al responder o vencer el tiempo aparece la explicación y un rótulo distingue la opción correcta. La acción siguiente lleva a otra pregunta o arranca la lectura. La opción de omitir deja la lectura disponible durante la carga y ante fallas del proveedor.

## Color y componentes

| Rol | Valor | Uso |
| --- | --- | --- |
| Verde buckram oscuro | `#183D34` | Fondo y navegación |
| Verde de acción | `#1F5F54` | Botón principal con doble filete |
| Blanco hueso | `#FBF6E6` | Controles y texto sobre verde |
| Papel | `#F2E7D0` | Fichas, formularios y pantallas interiores |
| Manila | `#E8D2AB` | Calendario y rótulo de la planta |
| Tinta | `#2A2118` | Texto principal |
| Violeta | `#5B2D8E` | Sellos y flor |
| Sepia | `#8A6A3B` | Planta marchita |

Los estados tienen texto y tratamiento visual. Los objetivos táctiles principales parten de 48 px. El foco usa un anillo, y los cambios de pantalla y de paso de lectura o repaso llevan el foco al inicio del contenido. Los botones comparten el mismo tratamiento de borde, radio y respuesta a la pulsación.

## Movimiento y medios

Al cargar la página, el nombre aparece letra por letra en dos líneas. La escritura termina antes del zoom y el fondo se desvanece para revelar la pantalla inicial. La secuencia dura 1,44 s y se cierra también al enfocar un control o presionar Escape. Una vez que el ingreso queda confirmado, se repite el zoom con el nombre completo para revelar la app. Al navegar entre Hoy, Biblioteca y Ajustes, la barra queda visible y la vista entrante se funde durante 300 ms. El sello de confirmación se estampa en 180 ms. Con movimiento reducido, la app entra directamente, los cambios de sección son inmediatos y el sello aparece estático.

La planta conserva su dibujo paramétrico y muestra el estado y el saldo de abono en texto. Tras el sello, los tres chorros marcan el riego y aparece el crecimiento que se acredita al cierre del día. Con movimiento reducido se muestra el resultado directo. Los sonidos se pueden apagar en Ajustes.

- `public/media/library-cover*.webp` es una fotografía editorial generada para esta app a partir de una descripción de un libro encuadernado en tela con una hoja seca. Se exportó en dos tamaños WebP, 360 × 240 y 720 × 480. Es decorativa.
- `public/media/reading-ambience.mp3` es un arreglo instrumental original de 32 segundos, sintetizado localmente. Se reproduce en bucle dentro del temporizador por elección de la persona. El archivo se solicita al reproducir.
- `public/media/reading-stamp.mp3` y `public/media/plant-watering.mp3` son efectos generados con ElevenLabs. Se solicitan al guardar una actividad con los efectos habilitados.

La [auditoría de UI/UX](../docs/ui-audit.md) registra las comprobaciones y sus límites.
