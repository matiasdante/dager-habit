# The Dager Habit

## Mundo visual: ficha de préstamo

La pantalla es la ficha pegada en la contratapa de un libro de biblioteca. Cada repaso es una fecha de vencimiento sellada; ningún logro es un contador ni una barra. El contrato completo vive en [.impeccable/surfaces/src.md](.impeccable/surfaces/src.md).

Modo **Operate**: celular primero (390 px), una mano, una acción principal por pantalla. Voseo rioplatense.

## Color

| Rol | Valor | Uso |
| --- | --- | --- |
| Verde buckram | `#1F5F54` | Campo del shell, barra de pestañas, botón principal |
| Manila | `#E3C48C` | Fichas |
| Blanco hueso | `#FBF6E6` | Campos, texto sobre verde |
| Tinta | `#2A2118` | Texto y trazos sobre manila |
| Violeta de sello | `#5B2D8E` | Solo sellos, fechas cumplidas y la flor |
| Sepia | `#8A6A3B` | Tinta de la planta marchita; nunca texto |

Sin rojo de alerta, degradés, vidrio ni sombras difusas.

## Tipografía

- **Courier Prime** (400 y 700): fechas, sellos, rótulos y el wordmark.
- **Archivo** (variable): acciones y cuerpo.
- Cuerpo de 17 px; objetivos táctiles de 48 px o más, botón principal de 64 px.

## Componentes

- **Ficha:** cartulina manila con filete de tinta de 2 px y radio de 14 px. Dentro de la ficha, radios de 8 a 12 px: ninguna píldora.
- **Botones secundarios y de cabecera:** fondo hueso con filete de tinta; se oscurecen a manila al apoyar el puntero o el dedo.
- **Botón principal:** verde con doble filete (tinta por fuera, hueso por dentro). Uno por pantalla, en la zona del pulgar.
- **Sello:** tinta violeta con borde doble, giro de 2 a 4 grados y una pulsación de 180 ms que se apoya sobre la fecha. Con `prefers-reduced-motion` aparece ya estampado. Pendiente lleva borde punteado.
- **Planta:** una función paramétrica dibuja todo a línea con el mismo esqueleto (`plant.ts`). Etapa de semilla a flor según los días cumplidos; cada nivel de marchitado inclina el tallo, curva las hojas y pasa la tinta de marrón a sepia; la planta que descansa queda acostada y punteada. La marca "Vida N" es un sello circular. Toda etapa tiene texto accesible y no depende del color.

## Reglas de copy

- Neutro y sin culpa: "Tenés 2 repasos", nunca "tu planta se muere".
- La planta que termina su vida es un reinicio registrado: "Vida 1, 9 días. Tu próximo día cumplido planta una semilla nueva".
- Solo caracteres de un teclado en español o inglés: nada de flechas, puntos medios, comillas angulares ni puntos suspensivos en un solo carácter. Comillas rectas y tres puntos.

## Verificación

Probado en Chromium a 390 px: sin scroll horizontal, objetivos de 44 px o más, foco visible y movimiento reducido. Pendiente de revisar con lector de pantalla y en un iPhone real.
