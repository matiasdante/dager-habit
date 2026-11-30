# Auditoría UI/UX de The Dager Habit

Revisión del 29 de noviembre de 2026. Alcance: Hoy, Biblioteca, Ajustes, Leer, Repaso e ingreso. Se verificaron estados iniciales, con libros y con repasos mediante una instancia con datos descartables.

## Impeccable

| Área | Puntaje | Evidencia |
| --- | --- | --- |
| Accesibilidad | 3/4 | Salto al contenido, foco al cambiar de vista o paso, estados textuales y movimiento reducido. Falta prueba con lector de pantalla. |
| Rendimiento | 3/4 | 62 KB estimados de JavaScript y CSS comprimidos. La foto pesa 13 KB en tamaño chico y 71 KB en tamaño grande. El audio de 193 KB se solicita al reproducir. Falta medición de Core Web Vitals con usuarios reales. |
| Sistema de diseño | 3/4 | Paleta, tipografías y controles compartidos. La planta usa tintas específicas para representar el marchitado. |
| Adaptación | 3/4 | Chrome a 320, 390, 768, 1024 y 1440 px. Falta Safari en un dispositivo real. |
| Coherencia | 3/4 | La ficha, la fecha de repaso y el sello comparten un lenguaje visual. Los formularios conservan algunos errores generales. |
| **Total** | **15/20** | Evaluación técnica acotada a los escenarios indicados. |

El sistema visual tiene una identidad coherente con el flujo. El detector de Impeccable encontró dos avisos en Biblioteca por el borde lateral de las portadas sin imagen. Se reemplazó ese borde por una portada de papel con filetes horizontales. El detector final devolvió cero hallazgos en el código, Hoy, Biblioteca y Ajustes.

## Wondel.ai

- **UX Heuristics, 8/10.** Hoy indica la tarea y destaca un botón prioritario incluso en 320 px. Después del primer volcado explica cuándo aparece la semilla. Biblioteca conserva la búsqueda a la vista, anuncia el estado y ofrece una salida cuando no encuentra resultados. Ajustes agrupa las tareas y acerca la confirmación al control.
- **Refactoring UI, 9/10.** Tamaño, peso y posición distinguen acción, calendario y planta. La escala tiene excepciones para los tamaños táctiles y el filete del sello.

### Resolución de los P2 en v1.3.0

| Prioridad | Ubicación | Corrección |
| --- | --- | --- |
| P2 | Volcado | El borrador local conserva el texto, la página y la sesión de lectura tras volver atrás o recargar. Hoy ofrece retomarlo y la app lo elimina al sellarlo o descartarlo. |
| P2 | Formularios de Ajustes | Se conservan los campos del error del servidor. Cada control afectado remite a su mensaje con `aria-describedby` y el foco vuelve al primer campo inválido. Los errores generales quedan en su formulario. |

En Ajustes se agruparon Hábito, Avisos y sonido, Cuenta y acceso, y Datos y respaldo. En Android, el panel de servidor se desplaza por separado y cada WebView recibe los cambios de insets después del ajuste nativo del teclado.

## Vercel Web Interface Guidelines

- Las tres secciones tienen enlaces, historial, título y `aria-current`. Se recorrió Ajustes con teclado en 320 y 390 px. La barra inferior dejó visibles los controles enfocados.
- Los controles visibles medidos en Biblioteca y Ajustes alcanzaron 44 × 44 px. El botón principal de Hoy entró en la primera pantalla en los cinco anchos.
- Contraste muestreado: texto sobre papel 12,88:1, texto secundario sobre manila planta 4,54:1, botón principal 6,88:1, sello 6,44:1 y navegación activa 7:1. El contorno de los campos dio 4,27:1.
- La introducción es decorativa y se cierra con Escape o al enfocar un control. Al presionar Tab, se revela el enlace para saltar al contenido sin tapar su foco. Los cambios de sección mantienen la barra y el historial.

[Vercel Web Interface Guidelines](https://vercel.com/design/guidelines)

## Google Modern Web Guidance

- HTML semántico para secciones, fechas, formularios y audio. Se verificaron el foco al navegar y el estado del control de reproducción.
- CSS Grid y tamaños intrínsecos resuelven el paso de una columna a dos. Se probó un título largo en 320 px sin desborde horizontal.
- La foto tiene dos tamaños que selecciona el navegador según el ancho y la densidad. Tanto la foto como las portadas declaran dimensiones. Las portadas cargan de forma diferida y el audio declara `preload="none"`. El reproductor se activa por interacción.
- La escritura cambia la opacidad de las letras con un ritmo CSS. El zoom anima `transform` y el fondo y las vistas entrantes animan `opacity`. Los pedidos de la app empiezan durante la introducción. Con movimiento reducido se omiten la introducción, el fundido y la animación del sello.

[HTML](https://developer.chrome.com/docs/modern-web-guidance/guides/html/html) · [Diseño adaptable](https://developer.chrome.com/docs/modern-web-guidance/guides/css/responsive-design) · [Movimiento](https://developer.chrome.com/docs/modern-web-guidance/guides/ui-behaviors/motion) · [Rendimiento](https://developer.chrome.com/docs/modern-web-guidance/guides/performance/performance)

### Revisión del 30 de noviembre de 2026

- En Chromium, los títulos de Hoy, Biblioteca y Ajustes tienen igual familia, tamaño y posición a 390 y 1440 px. La escala usa límites en `rem` y las fichas comparten el ancho de contenido. [Google Modern Web Guidance](https://developer.chrome.com/docs/modern-web-guidance/guides/css/responsive-design)
- Se descargó la copia SQLite desde los ajustes móviles y se verificó que el horario y la frecuencia sobrevivan a una recarga. Los formularios vinculan errores a su campo, anuncian el resultado y tienen foco visible. [Vercel Web Interface Guidelines](https://vercel.com/design/guidelines)
- Se guardaron y desactivaron recordatorios en Chromium. Las pruebas del servidor cubren el intervalo y la cancelación tras guardar una lectura. La entrega física de push en Android queda pendiente de prueba.

### Repaso con IA y fundido entre secciones

| Revisión | Evidencia |
| --- | --- |
| Impeccable | El detector devolvió cero hallazgos en los componentes y estilos modificados. La pregunta sobre manila dio 10,71:1 y el texto de las opciones sobre hueso, 14,62:1. |
| Wondel · heurísticas UX | La selección se puede corregir antes de responder. El resultado identifica en texto la opción correcta y explica por qué. La opción de omitir está disponible durante la espera y ante fallas. |
| Design Taste · layout | Cero hallazgos en el repaso a 320 y 390 px, incluidos resultado y error. A 1440 px detectó que el título de ajustes arranca en x=496. Coincide con el borde de la ficha porque pertenece a la columna junto al índice. |
| Vercel · interacción | Controles de respuesta de al menos 44 px, radio nativo operable con flechas, foco visible y error de URL vinculado al campo. Los resultados se anuncian y el foco llega al siguiente paso. |
| Google · diseño web moderno | El fundido usa `opacity` durante 300 ms y deja la navegación visible. Con movimiento reducido, el cambio es inmediato. Las opciones envuelven el texto en una columna móvil. |

Se probó el recorrido en Chromium a 320, 390 y 1440 px con notas ficticias y un proveedor local simulado. Quedan fuera de esta comprobación un lector de pantalla, un Android físico y las cuentas reales de los proveedores.

El temporizador se verificó en Chromium con una cuenta atrás completa, recarga, tres ritmos de tic y una sola campana. A 320 px, el movimiento reducido conserva los segundos y actualiza la barra por pasos. El aviso de vencimiento y la opción correcta se muestran en texto. El límite se puede desactivar desde Ajustes antes de empezar. [WCAG 2.2 · Tiempo ajustable](https://www.w3.org/WAI/WCAG22/Understanding/timing-adjustable.html)

[Vercel Web Interface Guidelines](https://vercel.com/design/guidelines) · [Google Modern Web Guidance sobre movimiento](https://developer.chrome.com/docs/modern-web-guidance/guides/ui-behaviors/motion)

## Design Taste

**GATE: OPEN 18 (rounds used up)**. Sin exenciones configuradas. Se aplicaron la alineación de bordes, una paleta compartida, una imagen propia en contexto y un gesto breve de entrada. El sello es el momento de confirmación del producto.

- **9 hallazgos de grilla y fichas.** El checker pide fichas de igual altura, títulos con la misma familia tipográfica, márgenes de 64 a 120 px en 1440 px y columnas de un ancho predefinido. La ficha de la tarea, el calendario y la planta tienen alturas que siguen su contenido.
- **4 hallazgos de composición.** El checker exige una portada de alto completo, secciones alineadas con la altura de la pantalla, secciones montadas directamente sobre `main` y un único título en la primera pantalla. Angular monta la vista operativa dentro de su componente y la ficha mantiene sus subtítulos.
- **2 hallazgos de navegación.** El checker busca en el DOM de Hoy los destinos de Biblioteca y Ajustes. Ambos enlaces y su historial se probaron con navegador.
- **3 hallazgos de contenido y movimiento.** El checker pide la categoría del producto en el título, un momento de su catálogo y quitar el texto bajo la lámina. Hoy conserva el nombre que coincide con el menú, el sello de guardado y el estado textual de la planta.

Quedaron siete avisos del checker. Entre ellos figuran los metadatos para compartir, la etiqueta dinámica del botón principal y la estimación de contraste de la navegación. La medición directa de la navegación activa dio 7:1.

El chequeo de rendimiento sobre la instancia final pasó en 390 y 1440 px, con cero fallos y cero avisos. Midió CLS 0 en las tres cargas de cada tamaño. En Chrome, 390 px a 1× cargó la imagen de 360 px y 390 px a 2× y 1440 px a 1× cargaron la de 720 px.

## Pruebas de navegador

Pasaron las ocho pruebas que corre la suite contra un servidor ya iniciado, incluyendo lectura, repaso, teclado, audio, pausas, respaldo e ingreso. La prueba de catálogo de la suite se omite en ese modo. Se verificó aparte con un catálogo local que devuelve una respuesta de ejemplo. El libro se guardó por la API. Con el service worker activo, el audio se reprodujo al pulsar el control y se detuvo al cancelar.

Después de incorporar la introducción y el fundido, pasaron diez pruebas de navegador en el mismo modo. En 320, 390 y 1440 px se observaron escritura, zoom, fundido y navegación Atrás con la barra estable y CLS 0 durante el arranque. Se comprobó la cancelación al activar movimiento reducido durante la introducción y la consulta independiente al catálogo local.

Quedaron fuera de la verificación el lector de pantalla, Safari en un iPhone, el escaneo con cámara física y los Core Web Vitals de campo.
