# Cerrar sesión Nauta y reacción más rápida · 2.4.7

Dos cambios pedidos tras usar 2.4.6 a diario: poder cortar el consumo de tiempo sin ir al router, y que la reconexión no tarde casi un minuto.

## Cerrar sesión Nauta y pausar

Nauta cobra mientras la sesión está abierta, haya o no tráfico. Apagar el router no garantiza cerrarla: la sesión puede seguir abierta en ETECSA, que es la causa del aviso «Sesión en uso».

**Cerrar sesión** está en la ventana (fila **Sesión Nauta**), en la barra flotante (botón de apagado junto a la chincheta) y en el menú del LED. Primero pausa la vigilancia, para que el login automático no vuelva a entrar, y después envía a `LogoutServlet` los datos de la sesión que AutoNauta abrió o vinculó: usuario, `CSRFHW`, `ATTRIBUTE_UUID` y el contexto de la página conectada.

- El cierre se da por bueno si Nauta responde `SUCCESS` o si el router vuelve a pedir acceso. Si no se confirma, la sesión guardada se conserva para reintentar y el estado queda en rojo.
- Sin datos de sesión (abierta desde otro equipo o navegador), AutoNauta no puede cerrarla. Solo informa «No había una sesión Nauta abierta» cuando el router pide acceso; el formulario del portal no basta, porque aparece también con una sesión abierta.
- Para reconectar, pulsa **Iniciar**.
- La confirmación tiene **No volver a preguntar**. Se puede reactivar con **Preguntar antes de cerrar sesión** en el menú del LED.

`LogoutServlet` es un destino propio: la consulta del contador sigue sin poder alcanzarlo, la petición de cierre no sigue redirecciones y solo se envía al origen `https://secure.etecsa.net:8443/`.

### Cierre programado

**Programar** pide una hora; si ya pasó hoy, se usa la de mañana (máximo 24 horas). A esa hora AutoNauta cierra la sesión y pausa, con hasta tres intentos si falla la red. La hora sigue al reloj de Windows y se pierde al cerrar el programa. La computadora debe estar encendida y sin suspender.

### Datos de sesión que ya no se pierden

Antes, cuando una caída mostraba el formulario del portal, AutoNauta borraba los datos de la sesión aunque Nauta luego respondiera «Sesión en uso». Esa sesión seguía abierta y ya no se podía cerrar. Ahora los datos se sustituyen con un login nuevo y se borran solo cuando Nauta confirma que la sesión caducó.

## Reacción más rápida a una caída

En una prueba real con VPN, de **Iniciar** al login pasaban unos 51 segundos: 20 para que fallara la comprobación de Internet y otros 31 para confirmarla con una segunda comprobación igual de lenta. El login tardaba 1 segundo.

- **Sondas escalonadas:** si la primera sonda pública (Google) no responde en 1,2 s, se lanza la segunda (Microsoft) en paralelo y gana la primera respuesta. Con Internet normal la primera contesta en unos 600 ms y no se hace otra petición.
- **Router consultado en paralelo:** si la sonda tarda más de 1,5 s, se pregunta al router mientras tanto. Si su respuesta envía al portal Nauta, la caída queda confirmada sin esperar a la sonda ni repetirla. Otra conexión que funcione (otro adaptador) suele responder antes de ese margen y evita el login.
- **Página del router reconocida:** Nauta responde a la URL de prueba de Microsoft con una página HTTP 200 que manda al portal, no con una redirección HTTP. Se acepta solo si contiene la dirección exacta `https://secure.etecsa.net:8443`; `http://`, otro puerto, `:8443@otro-sitio`, `secure.etecsa.net.otro-dominio`, un texto que solo nombre el portal o un formulario suelto no cuentan. Esto decide cuándo mirar el portal; la contraseña sigue enviándose únicamente al portal HTTPS validado.
- **Motivo registrado:** si el router no confirma la caída, «Verificando caída» indica la causa (DNS, tiempo agotado, HTTP sin redirección o destino no reconocido) con protocolo, servidor y puerto, nunca parámetros que puedan llevar datos de sesión.

Resultado en la misma prueba real: de **Iniciar** al login, **2 segundos**; Internet de vuelta en 3.

## Validación y límites

121 pruebas del núcleo correctas (14 nuevas), interfaz revisada con `--ui-smoke` y capturas de la ventana, la barra, el menú y los dos diálogos. El usuario probó en Nauta Hogar el cierre manual, el reinicio tras cerrar y la detección rápida.

No se probó el cierre programado con una espera real de horas, ni una caída de la línea distinta de un cierre de sesión. No se cambió la espera de 90 segundos entre logins cuando Nauta responde «Sesión en uso».
