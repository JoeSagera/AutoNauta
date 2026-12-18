# Control de red

Abre **Control de red** desde la ventana de AutoNauta, el menú junto al reloj o el acceso directo `AutoNauta.exe --control-red`. Las tres opciones muestran la misma vista dentro de AutoNauta. Usa **Aplicaciones** para volver a esta vista y **Resumen** para regresar al inicio sin retirar reglas. Consulta la [guía de migración y VPN](MIGRACION.md). El botón de cierre de la ventana oculta el programa junto al reloj.

Al entrar por primera vez, Windows pide permiso para iniciar un auxiliar del mismo ejecutable sin ventana. El auxiliar gestiona la medición, los bloqueos y la QoS. La interfaz, el portapapeles y la reconexión permanecen con los permisos de la sesión normal. Si cancelas el aviso puedes seguir editando perfiles. Pulsa **Actualizar** para volver a solicitar el permiso.

## Identificar aplicaciones y cambiar varias reglas

Busca con **Ctrl+F** por archivo, ruta, carpeta, descripción o fabricante. La columna **Carpeta · Descripción** indica la carpeta que contiene el ejecutable. Al seleccionar una fila verás su ruta y los datos de versión disponibles. Los nombres y descripciones proceden de los archivos y no verifican su autenticidad.

**Permitir todas las visibles** afecta a todos los resultados editables de la pestaña y la búsqueda, incluidos los que requieren desplazamiento. Omite los protegidos. Si el estado es mixto, el primer clic permite todos y el segundo los bloquea. El cambio se guarda solo en el perfil seleccionado. Revisa **Mis reglas** antes de aplicar, especialmente si incluyes servicios. Los programas que aparezcan después no se bloquean automáticamente.

## Mi conexión

Elige el plan o escribe la bajada y la subida en kb/s. Cambiar un valor pasa a **Personalizada**. La selección se comparte entre perfiles y se conserva en `conexion.json`. Las velocidades son referencias para comparar resultados y orientar el prompt. No se aplican automáticamente como topes.

Los diez ajustes predefinidos son una lista local revisada en diciembre de 2026. Las cinco ofertas residenciales de [ETECSA](https://www.etecsa.cu/es/internet/nauta-hogar) se distinguen por [horas, precio y velocidad](https://www.directoriocubano.info/panorama/etecsa-anima-a-mejorar-nauta-hogar-pero-los-clientes-reclaman-otra-prioridad-compren-las-baterias-de-las-radiobases/). Las cinco opciones de [Nauta Hogar Plus](https://www.suenacuba.com/nauta-hogar-plus) indican velocidades máximas. Si tu contrato difiere, utiliza los valores de tu proveedor.

## Medir conexión

**Iniciar prueba** hace solicitudes HTTPS a [Cloudflare](https://developers.cloudflare.com/network-quality/reference/measurement-endpoints/). El servidor recibe la IP de origen y datos sintéticos. La prueba breve transfiere 512 KiB de bajada y 128 KiB de subida. La normal adapta el tamaño a la primera transferencia, con un máximo de 8 MiB de bajada y 2 MiB de subida. Las cabeceras y retransmisiones pueden consumir datos adicionales. Usa la prueba normal para comparar conexiones rápidas y cierra antes otros programas que usen la red.

AutoNauta usa dos transferencias simultáneas, mide la mediana de cinco solicitudes HTTPS sin carga y calcula la variación media absoluta entre solicitudes sucesivas. Es una implementación propia inspirada en la [metodología de Ookla](https://s1.ooklaserver.org/help/guides/how-does-speedtest-measure-my-network-speeds). Los resultados dependen de la ruta, la VPN y el servidor. La latencia HTTPS difiere del ping del juego.

Windows identifica el enlace local. Una red compartida por un teléfono aparece como Wi-Fi o Ethernet. Con un módem móvil administrado por Windows se muestra la generación si está disponible. En una interfaz virtual, el enlace físico subyacente se estima cuando hay un único candidato. Si el tipo cambia durante la prueba se indica en el resultado.

El archivo local `velocidad.json` conserva hasta 100 mediciones completas con fecha local, enlace, modo, volumen, velocidades, latencia y variación. Selecciona una fila para compararla con el plan configurado actualmente. **Borrar historial** requiere confirmación. Las pruebas canceladas o fallidas no se guardan.

## Consultar IA

Pulsa **✦ Consultar IA** y selecciona qué incluir. El perfil en edición siempre orienta la consulta. Programas y servicios son opciones independientes e incluyen el inventario de la categoría completa, incluso con la búsqueda activa. Puedes excluir el consumo, elegir si incluyes el plan, el tipo de conexión, las últimas 1, 5, 10 o 20 pruebas o todo el historial. Cada resultado incluye su fecha y su tipo de enlace. Escribe solo lo que quieras compartir en la nota opcional.

**Generar y copiar** muestra el texto y lo copia al portapapeles de Windows. Revisa los nombres y elimina información personal antes de pegarlo en otro servicio. Si editas el texto pulsa **Volver a copiar**. No se envía automáticamente a una IA ni se aplican las recomendaciones.

### Pegar y revisar sugerencias

1. Genera un prompt nuevo con los programas o servicios que te interesan. El prompt solicita a la IA un bloque con el perfil, nombres del inventario y cambios concretos.
2. Con el mismo perfil seleccionado pulsa **Pegar respuesta de IA**. Puedes pegar la respuesta completa con **Pegar respuesta** o escribir el texto y pulsar **Analizar**.
3. Compara **Guardado** con **Propuesta**. Selecciona una fila para ver la ruta. Las propuestas empiezan desmarcadas. Puedes elegir varias o usar **Marcar todo**. Los avisos identifican líneas omitidas.
4. **Guardar selección** actualiza solo esas preferencias. **Guardar y aplicar** también activa el perfil completo, incluidas las reglas que ya tenía. Si Windows rechaza la activación, las preferencias quedan guardadas para corregirlas y reintentar.

Ejemplo para Gaming con nombres ficticios

```text
AUTONAUTA | Gaming
Juego.exe | permitir | alta | 0
Sincronizar.exe | permitir | baja | 256
Actualizador.exe | bloquear | mantener | mantener
FIN AUTONAUTA
```

Las columnas indican nombre, acceso, prioridad y límite de subida en kb/s. **mantener** conserva el valor anterior y **0** retira el tope. Para un servicio usa el nombre del inventario, por ejemplo `Servicio BITS`, y mantén ambos campos de QoS. También se admiten filas sin cabecera o líneas directas como `Bloquear: Actualizador.exe`. Si falta la cabecera, verifica tú mismo el perfil elegido. La prosa libre no se convierte en reglas.

Se omiten rutas que no figuran en el inventario, nombres ambiguos, duplicados y elementos protegidos. AutoNauta no ejecuta comandos de la respuesta. Revisa las sugerencias antes de guardarlas.

![Revisión de cambios de ejemplo](revision-ia.png)

## Preparar Gaming sin bloquear otros programas

1. Elige **Gaming** y busca el ejecutable del juego con **Ctrl+F**. Si está cerrado, usa **+ Ejecutable → Prioridad y subida**. Revisa la ruta para distinguir el juego de su lanzador.
2. Mantén marcada la casilla del juego. Haz doble clic en la fila, elige **Alta** y deja el límite en **0**. Guarda.
3. En **Con tráfico**, pulsa el encabezado **Subida** para ordenar cada grupo. Si una sincronización consume la subida, edítala con prioridad **Baja** y prueba un límite acorde con tu conexión. Por ejemplo, 256 kb/s equivalen a 32 kB/s. El contador muestra bytes por segundo y el editor pide kilobits por segundo.
4. Revisa **Mis reglas** y pulsa **Aplicar perfil**. **Ahora** muestra la regla de AutoNauta aplicada. Las columnas **Prioridad** y **Tope subida** pertenecen al perfil que estás editando. Comprueba la latencia y la pérdida durante una partida con y sin el perfil.
5. Minimiza el panel. Para cambiar de actividad, elige otro perfil y aplícalo. **Desactivar** o **Salir** de AutoNauta retira las reglas temporales y conserva las preferencias.

![Ejemplo de Gaming con datos simulados](control-red-ejemplo.png)

### Acceso, prioridad y límites

La casilla marcada indica que AutoNauta permite el acceso en ese perfil. Cambia la casilla con un clic o con la barra espaciadora. El bloqueo prevalece y pausa cualquier regla QoS guardada para ese ejecutable. Para borrar la prioridad y el tope, permite el ejecutable, abre el editor, pulsa **Restablecer** y guarda. Vuelve a aplicar el perfil.

**Alta** solicita DSCP 46 y **Baja** solicita DSCP 8. **Normal** deja el tráfico sin marca propia. [La QoS de Windows actúa en el emisor](https://learn.microsoft.com/windows-server/networking/technologies/qos/qos-policy-faq). La bajada solo se mide. La prioridad depende de que el equipo de red respete DSCP. Una VPN puede cambiar u ocultar las marcas. No hay reserva de ancho de banda ni garantía de latencia. Comprueba el límite con conexiones nuevas. Las políticas de Windows pueden limitar por flujo, por lo que varias conexiones simultáneas pueden superar la cifra en conjunto.

AutoNauta usa el módulo nativo [NetQos](https://learn.microsoft.com/powershell/module/netqos/new-netqospolicy) de Windows PowerShell para crear y comprobar políticas de salida temporales por ruta en ActiveStore. Mientras haya políticas mantiene abierto un proceso auxiliar sin ventana. Cuando se cierra la comunicación con el panel, el auxiliar elimina y verifica sus propias políticas. Si se interrumpe el auxiliar a la fuerza, reiniciar Windows elimina las políticas temporales. No se instalan controladores ni se cambia el proxy.

Los perfiles se guardan en `%LOCALAPPDATA%\AutoNauta` bajo la cuenta que ejecuta el panel. `red.json` conserva las listas de bloqueo y `qos.json` guarda prioridad y subida. Los perfiles empiezan vacíos. Las reglas afectan a todo el equipo, incluida la red local. AutoNauta no anula las restricciones de simplewall ni del firewall de Windows. Si cambia la ruta de un programa, retira la regla antigua y elige el archivo nuevo.

## Qué mide

La tabla suma eventos de envío y recepción TCP y UDP por proceso y agrupa por ruta. **Total** suma ambas direcciones desde que abriste el panel. Las unidades de tamaño usan múltiplos de 1024. Las velocidades son aproximadas. El tráfico local, las VPN, las ráfagas de eventos y los procesos que terminan antes de la lectura pueden producir diferencias con el contador de la interfaz. No se almacena contenido de paquetes ni un historial de conexiones. Los PID sin ruta no se pueden bloquear.

En **Servicios**, el consumo es una estimación del proceso anfitrión cuando el inventario detecta un solo servicio. No sumes las cifras de ambas vistas. Si el proceso aloja varios servicios, se indica **Compartido**. El filtro de servicio requiere un SID habilitado. Windows puede compartir identidades entre servicios de un mismo anfitrión. Evita bloquearlos si desconoces su función. AutoNauta protege su propio proceso, svchost.exe y varios servicios esenciales. Bloquear aplicaciones puede reducir la congestión que genera esta PC. No reserva ancho de banda ni controla otros dispositivos del router.

## Decisiones de implementación

Se estudió [simplewall, revisión 529f5b6](https://github.com/henrypp/simplewall/tree/529f5b652b53a5ef61278650fd3277ddab3ef94a), publicado bajo [GPLv3](https://github.com/henrypp/simplewall/blob/529f5b652b53a5ef61278650fd3277ddab3ef94a/LICENSE). Esta implementación en C# usa las API de Windows sin incorporar código de simplewall.

- En [wfp.c](https://github.com/henrypp/simplewall/blob/529f5b652b53a5ef61278650fd3277ddab3ef94a/src/wfp.c), simplewall instala filtros en varias capas y maneja permisos y bloqueos. AutoNauta limita su alcance a ALE_AUTH_CONNECT V4/V6, con una subcapa propia y [sesión dinámica de WFP](https://learn.microsoft.com/windows/win32/fwp/object-management). Cada sustitución se hace en una transacción.
- [packages.c](https://github.com/henrypp/simplewall/blob/529f5b652b53a5ef61278650fd3277ddab3ef94a/src/packages.c) documenta el criterio de identidad de servicio. AutoNauta usa ALE_USER_ID con descriptor de seguridad para el SID del servicio y ALE_APP_ID para ejecutables.
- [network.c](https://github.com/henrypp/simplewall/blob/529f5b652b53a5ef61278650fd3277ddab3ef94a/src/network.c) consulta tablas de conexiones. Para medir bytes, AutoNauta consume el [proveedor de eventos del sistema](https://learn.microsoft.com/windows/win32/etw/configuring-and-starting-a-systemtraceprovider-session) en memoria. La sesión se detiene al salir de AutoNauta. Si se interrumpe el proceso abruptamente puede quedar una sesión de trazado hasta iniciar la medición en otra sesión o reiniciar Windows.