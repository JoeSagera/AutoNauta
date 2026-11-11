# Robustez ante apagones, cambios de hora y adaptadores virtuales · 2.4.6

Tres correcciones surgidas de una revisión del código de 2.4.5. No cambian la interfaz ni el protocolo con el portal.

## Configuración que sobrevive a un apagón

Antes, `config.json` se escribía sin forzar el volcado a disco y sin copia. Un corte de corriente inmediatamente después de guardar podía dejarlo vacío o lleno de ceros, y en ese estado AutoNauta mostraba un error y no abría hasta que alguien reparase el archivo a mano.

Ahora cada guardado vuelca los datos al disco antes de sustituir el archivo, de modo que queda la versión anterior o la nueva, nunca una parcial. Después escribe del mismo modo `config.json.bak`, con idéntico contenido. Si al abrir `config.json` no se puede leer, se usa la copia, se anota **Configuración recuperada** en `eventos.log` y el siguiente guardado repara el archivo principal.

- La copia refleja siempre el último guardado completo. **Eliminar cuenta** quita usuario, contraseña y contexto de sesión de los dos archivos.
- Si la copia no se puede escribir, el guardado principal no falla: se descarta la copia antigua, para que nunca conserve credenciales más viejas que `config.json`, y se reintenta en el siguiente guardado.
- Si `config.json` no existe, se parte de una configuración nueva aunque quede una copia: borrar el archivo sigue sirviendo para empezar de cero.
- Si ninguno de los dos se puede leer, se mantiene el aviso anterior y no se sobrescribe nada.

La copia está en `%LOCALAPPDATA%\AutoNauta` y tiene la misma protección que el original: contraseña y contexto cifrados con DPAPI, usuario y preferencias legibles. No debe compartirse.

## Plazos que no dependen de la hora de Windows

La espera de 90 segundos entre logins, la gracia de 3 minutos tras un login aceptado y el minuto entre consultas del contador se comparaban con la hora del sistema. Si Windows corregía el reloj hacia atrás, por ejemplo al sincronizarlo justo cuando vuelve Internet, esos plazos quedaban en el futuro: con una hora de corrección no habría otro login automático durante esa hora.

Ahora se miden con tiempo transcurrido (`SteadyClock`): una lectura inicial de la hora más el contador monotónico del sistema. Las horas que se muestran al usuario, como «Consultado a las…», siguen usando la hora real.

## El portal se consulta por el adaptador físico

Para elegir la interfaz del router se daba prioridad a cualquier adaptador de tipo Ethernet con puerta de enlace, y solo se descartaban WireGuard y Wintun. Los adaptadores virtuales de VPN de tipo LAN, como Radmin VPN o Hamachi, se presentan como Ethernet con su propia puerta de enlace: con Wi‑Fi real y una de esas VPN conectada, podían elegirse en lugar del Wi‑Fi y el portal se consultaba por la interfaz equivocada.

El orden es ahora Ethernet físico, Wi‑Fi físico y, solo como último recurso, el resto. «Físico» usa el mismo criterio que ya aplicaban la comprobación de enlace y las velocidades. Los adaptadores virtuales no se excluyen, para no cambiar el comportamiento en equipos donde no se reconoce ningún adaptador físico.

## Comprobaciones del 10 de noviembre de 2026

- 107 pruebas del núcleo correctas, seis nuevas: recuperación desde la copia con archivo vacío, con ceros y con JSON truncado; reparación del principal al volver a guardar; cuenta eliminada también en la copia; fallo al escribir la copia sin impedir el guardado y con reintento; plazos por tiempo transcurrido en el reloj y en el motor; prioridad de adaptadores físicos frente a Radmin, Hamachi, TAP y Hyper‑V.
- Compilación sin avisos con `/warn:4`.
- Interfaz al 100 %: una ejecución de `--ui-smoke` con el candidato 2.4.6.0 terminó sin errores y con las 34 capturas; el título muestra `AutoNauta 2.4.6 beta`. No se repitió al 150 % ni al 200 % porque no hay cambios de diseño.
- Instalación local 2.4.6.0 sobre la 2.4.5 en uso: `config.json` quedó intacto, la entrada de inicio con Windows coincide con la ruta instalada y un arranque con `--startup` llegó a **Internet conectado**. `config.json.bak` aparece con el primer guardado de la nueva versión, no al abrirla.
- ZIP local validado con `Validar-Paquete.ps1`: cuatro archivos, licencia MIT, versión y SHA256. Esta actualización no publica una nueva Release por sí sola; la última Release pública sigue siendo 2.4.4.

## Límites

No se provocó un corte de corriente real ni se cambió la hora del sistema: las pruebas dañan el archivo a mano y usan un reloj simulado. El volcado a disco depende de que la unidad respete la orden; un disco que la ignore puede seguir perdiendo el último guardado, y para ese caso existe la copia. La elección del adaptador se comprobó con descripciones conocidas de adaptadores, no con esas VPN instaladas. Sigue siendo una beta.
