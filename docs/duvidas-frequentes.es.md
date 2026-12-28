# Preguntas y errores frecuentes

<!-- Versão em espanhol de duvidas-frequentes.md, mostrada com o programa em espanhol. Mesmas seções e perguntas, na mesma
ordem: um teste confere. Os nomes dos menus do PS3 são os do guia oficial do console em espanhol. -->

## Antes de enviar nada

**¿Qué tengo que hacer en la PS3 cada vez que la enciendo?**
Activa el HEN y espera a que aparezca el aviso de webMAN en la pantalla. Sin ese aviso, webMAN no está cargado y el
programa no puede comunicarse con la consola. Hay que hacerlo cada vez que se enciende la PS3.

**La PS3 no aparece en la búsqueda. ¿Qué hago?**
Comprueba, en este orden: que el HEN esté activado y haya aparecido el aviso de webMAN; que la PS3 y el PC estén
conectados al mismo router; y que la PS3 no esté en una red de invitados. Si nada de eso ayuda, escribe a mano la dirección
de la PS3 (en la consola: Ajustes > Ajustes de red > Ajustes y lista de estado de conexión).

**La PS3 abre sola la página de configuración de webMAN (`setup.ps3`) y a veces se cuelga. ¿Es culpa del programa?**
No es PS3 Kit: nunca pide esa página. La abre el menú de juegos de webMAN (la opción "sMAN GUI"), que aparece al pulsar
START, o L2 + R2 a la vez, en el menú de la PS3. Un mando apoyado en la mesa suele pulsar L2 y R2 con su propio peso. Si la
lista de juegos está vacía, como en una consola recién formateada, ese menú manda actualizarla y abre la configuración en
el navegador de la PS3; si se repite muchas veces, la consola puede colgarse. Para resolverlo, desmarca "sMAN GUI" en la
configuración de webMAN y guarda, o deja el mando apoyado de forma que no se aprieten los gatillos.

## Red

**La PS3 está en Wi-Fi y el envío tarda muchísimo. ¿Es normal?**
Sí. El Wi-Fi de la PS3 es lento, a veces no llega a 3 MB/s. Es mejor conectarla con un cable de red: así, un juego de 10 GB
suele tardar entre 10 y 15 minutos.

**Mi PC está en Wi-Fi y la PS3 por cable. ¿Funciona?**
Funciona. Da igual cómo se conecte el PC, siempre que esté en el mismo router que la PS3. Lo que marca la velocidad es la
conexión de la PS3.

**El programa dice que la PS3 está en otra red.**
La dirección que escribiste es de una red distinta a la del PC. Comprueba que los dos estén en el mismo router y que la
dirección de la PS3 no haya cambiado.

**La PS3 no responde ni al ping, aunque está encendida.**
Las redes de invitados y la opción "aislamiento de clientes" (o "aislamiento de AP") del router impiden que los
dispositivos se vean entre sí. Conecta el PC y la PS3 a la red principal y desactiva el aislamiento.

**La dirección de la PS3 cambia de vez en cuando.**
El router puede darle una dirección nueva a la consola. Para resolverlo del todo, fija la dirección de la PS3 en el router
(reserva de DHCP, que suele estar en la sección "DHCP" o "LAN").

**La PS3 responde, pero el envío por FTP falla.**
Un antivirus o firewall del PC, o el propio webMAN, está bloqueando el puerto del FTP. Permite PS3 Kit en el firewall de
Windows cuando te lo pida. Si webMAN tiene un límite de direcciones o el modo ADMIN activado, mira la pregunta sobre
seguridad, más abajo.

**¿Puedo conectar la PS3 directamente al PC, sin router?**
Sí, con un cable de red común, si el PC tiene un puerto de red libre. Conecta el cable, espera más o menos un minuto y abre
la pantalla Conectar: el programa detecta el cable y te muestra la dirección que debes escribir en la PS3. No cambia nada
en la configuración de Windows. Mientras esté así, la PS3 no tendrá internet.

**Uso una VPN o una máquina virtual y el programa no encuentra la PS3.**
Puede que Windows esté buscando por el camino equivocado. En la pantalla Conectar, en "Adaptador de red para comunicarse
con la PS3", elige el adaptador que está en el mismo router que la consola. La opción solo aparece si hay más de un
adaptador conectado.

## Envío e instalación

**¿Puedo instalar desde una memoria USB conectada a la PS3?**
Mejor no. El programa envía al disco interno de la PS3, que es mucho más rápido y fiable.

**¿Cuánto espacio libre necesito?**
El doble del tamaño de lo que envías, más un margen de 2 GB. El archivo enviado y el juego instalado conviven hasta que
termina la instalación. Al acabar, la PS3 borra sola el archivo de los juegos grandes; el de los paquetes pequeños lo borra
el programa cuando puede confirmar la instalación. Si el espacio no alcanza, el programa te avisa.

**¿Cómo envío ROMs?**
Arrastra la carpeta donde están, con el nombre del sistema: `SNES`, `NES`, `MEGADRIVE`, `GBA`, `MAME` y los demás que
reconoce webMAN. También sirve un archivo suelto si la extensión no deja dudas (`.sfc`, `.nes`, `.gba`). Todo va a
`/dev_hdd0/ROMS/`, a la carpeta de cada sistema. Para que aparezcan, la PS3 necesita la opción ROMS marcada en la página de
configuración de webMAN, ROMS/PKG Launcher (viene con el instalador de webMAN MOD) y RetroArch.

**¿Qué pasa con un juego que se omitió?**
Un juego se omite cuando su instalación pasa mucho tiempo sin avanzar en la PS3: el programa sigue con el siguiente y, al
final, te pregunta si quieres volver a intentarlo. La falta de espacio es otra cosa: aparece como error, con el espacio que
hay y el que hace falta. En ese caso, borra de la PS3 lo que ya no uses y vuelve a enviarlo.

**La PS3 no instaló sola (falló `install.ps3`).**
Eso depende de la versión de webMAN y puede fallar. El archivo ya está en la PS3, así que puedes instalarlo a mano: en el
menú de la consola, entra en Juego > Package Manager > Install Package Files > Standard y elige el archivo.

**Marqué el modo de red inestable y el archivo se envió por FTP de todos modos. ¿Por qué?**
En ese modo es la PS3 la que descarga el archivo del PC, y su sistema de descargas solo se lleva bien con los paquetes
(`.pkg`). Los temas, las imágenes de disco y las carpetas van por FTP, que continúa donde quedó si se corta la red.

**En el modo de red inestable el envío se detuvo y no sigue. ¿Qué hago?**
Mira la TV: cuando falla una descarga, la PS3 puede dejar un aviso abierto que frena las siguientes. Cierra el aviso y
vuelve a intentarlo. Si no se arregla, reinicia la PS3 y activa el HEN otra vez.

**¿El programa toca archivos que no son suyos?**
Por su cuenta, no: al enviar, nunca reemplaza un archivo que no haya enviado él (le pone otro nombre al nuevo) y solo
limpia lo que él mismo envió. Si ya había enviado un tema o una carátula, los reemplaza por la versión nueva. Lo demás,
solo con tu permiso: en la Biblioteca puedes eliminar algo que el programa no envió, después de una advertencia más seria,
y en la pantalla Partidas te pregunta antes de reemplazar una partida por otra.

**¿Cómo me entero de que salió una versión nueva de PS3 Kit?**
Al abrirse, el programa consulta su página en GitHub y, si hay una versión nueva, muestra una franja en la parte de arriba
de la ventana. No descarga ni cambia nada por su cuenta: el botón de la franja abre la página de actualización del sitio de
PS3 Kit, con las novedades y los pasos para actualizar. Para desactivar el aviso, abre la ventana Acerca de.

## Códigos de error que aparecen en la TV

Los códigos son de la propia PS3, no de PS3 Kit. Estas son las causas más comunes; un mismo código puede tener otra.

**La TV mostró el error 80029563, 80029564 u 80029567 al instalar un paquete. ¿Qué es?**
Casi siempre significa que el desbloqueo no está activo en esta sesión: si tu consola usa HEN, actívalo de nuevo y repite
la instalación. Si continúa, el paquete llegó incompleto (envíalo otra vez) o no sirve para el tipo de desbloqueo de tu
consola.

**La TV mostró el error 80010006 al instalar. ¿Qué es?**
La PS3 intentó instalar un paquete que ya no está en la carpeta. Pasa cuando una orden de instalación queda esperando
detrás de un aviso abierto en la TV y, mientras tanto, el archivo se borra. Cierra el aviso y envía el paquete otra vez.

**La TV mostró el error 80023324 en medio de una descarga. ¿Qué es?**
Se detuvo la descarga que hacía la PS3. Es común con un Wi-Fi débil. Cierra el aviso en la TV y vuelve a enviar; si se
repite, desmarca el modo de red inestable para que el envío vaya por FTP.

**La TV mostró el error 8071053D u 80710092 en el modo de red inestable. ¿Qué es?**
La PS3 no pudo llegar a tu PC para descargar el archivo. Comprueba que el firewall de Windows permita PS3 Kit, que ningún
antivirus lo esté bloqueando y que los dos equipos estén en la misma red. Sin el modo de red inestable, el envío va por FTP
y no depende de eso.

## Seguridad

**¿Cómo hago que webMAN sea más seguro?**
Activa el modo ADMIN de webMAN, o limita el acceso a la dirección de tu PC, en la configuración de webMAN. Así, otros
dispositivos de tu red no podrán tocar la consola. Si después de activarlo el programa deja de encontrar la PS3, revisa esa
configuración.
