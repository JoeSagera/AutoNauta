# AutoNauta 3.0 beta

En **Resumen** se ven las tasas del equipo, la latencia TCP, la pérdida cuando hay muestras suficientes y el estado de las tres áreas. El gráfico acumula hasta 60 muestras mientras el resumen está visible. **Medir conexión** genera tráfico real.

![Resumen con datos de ejemplo](resumen-suite.png)

## Pasar a AutoNauta sin interrumpir la VPN

1. Abre **VPN → Cargar túneles** y acepta el aviso de Windows. La columna **Configuración** identifica dónde se guardó la copia. El estado del servicio se consulta por nombre. Si hay dos copias con el mismo nombre se muestra la de AutoNauta. Un servicio activo no prueba que el servidor remoto esté disponible. Revisa el último intercambio y los contadores.
2. Si necesitas incorporar otros túneles, elige **Importar ZIP o .conf**. Usa una exportación oficial de confianza. Las entradas se procesan en memoria y se guardan cifradas con DPAPI de equipo bajo `%ProgramFiles%\AutoNauta VPN\Tunnels`, con acceso para administradores y SYSTEM. Se rechazan scripts y no se sobrescriben duplicados. El ZIP original sigue conteniendo claves. Conserva una copia de seguridad cifrada en un lugar privado. No lo compartas ni lo incluyas en consultas a IA.
3. Mantén el servicio anterior hasta disponer de una ventana de mantenimiento y de acceso alternativo. Cambiar de motor requiere una desconexión y durante ese intervalo el tráfico puede salir fuera de la VPN. Cuando puedas interrumpirla, desconecta el túnel anterior y conecta la copia desde AutoNauta. Comprueba el intercambio, la navegación y las rutas previstas. Si falla, desconecta el nuevo túnel y vuelve al cliente original. Conserva los originales hasta verificar también el arranque de Windows.
4. **Conectar** instala un servicio de inicio automático. **Desconectar** lo retira, conservando el archivo. Salir de AutoNauta no detiene la VPN. Evita cambiar túneles desde dos administradores simultáneamente. Desinstalar el cliente oficial puede afectar a los servicios y al controlador compartido.

La primera importación copia los binarios verificados de WireGuard para Windows 1.1.1 desde la instalación local. El motor queda separado de las actualizaciones del cliente original. Una versión nueva requiere revisar y actualizar las huellas en el código. La gestión de claves, edición y exportación de túneles no forman parte de esta versión. [Interfaz oficial de servicios](https://github.com/WireGuard/wireguard-windows/blob/master/docs/enterprise.md) y [licencia del proyecto](WireGuard-LICENSE.txt).

## Revisar simplewall

En **Aplicaciones** selecciona **simplewall** y abre **Mis reglas**. **Importar simplewall** permite actualizar el perfil desde un XML. Reemplaza los permisos guardados de ese perfil tras confirmar. La configuración de QoS se mantiene. Revisa servicios, paquetes, aplicaciones de VPN, juegos y llamadas antes de aplicar.

La importación convierte las entradas sin permiso en bloqueos salientes explícitos. Una entrada permitida significa que AutoNauta no la bloquea. Los filtros de otros programas siguen teniendo efecto. Las aplicaciones nuevas quedan permitidas por defecto. Se omiten destinos protegidos o sin identidad compatible. Los bloqueos solo están activos mientras AutoNauta mantiene la sesión de filtrado. **Desactivar** retira las reglas propias. No se reproducen reglas entrantes, listas globales, excepciones por dirección o puerto, eventos de paquetes ni el bloqueo por defecto de [simplewall](https://github.com/henrypp/simplewall).

**Conexiones** consulta TCP y puertos UDP de IPv4 e IPv6. Pausa la lista y usa doble clic para buscar el ejecutable en **Aplicaciones**. Algunos procesos protegidos no publican la ruta. Los contadores se atribuyen a procesos, no a identificadores de paquetes. Consulta la [guía de perfiles y QoS](CONTROL-RED.md).