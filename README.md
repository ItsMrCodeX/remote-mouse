# LanPad

Convierte un móvil Android en ratón, teclado y panel de control de un PC Windows por la red local. Funciona con el PC por Ethernet y el móvil por Wi‑Fi, con los dos por cable, con los dos por Wi‑Fi o a través de un PLC, switch o punto de acceso. Solo necesita que los dos equipos se vean por IP.

El receptor es una app de bandeja: no abre ventana al arrancar. El mando es una app Android con touchpad a pantalla completa, teclado y paneles de media, apps, energía y portapapeles.

## Qué incluye

- Descubrimiento UDP por broadcast y multicast, con conexión manual por IP o nombre de host e historial.
- Emparejamiento con PIN de 6 dígitos, secreto de 32 bytes, DPAPI en Windows y Android Keystore en el móvil.
- Sesión TCP cifrada con AES‑GCM, clave HKDF por frame, contador monótono, rechazo de replay y heartbeat.
- Touchpad nativo con gestos: un dedo mueve, tap hace clic, dos dedos hacen scroll, dos dedos tap hacen clic derecho, doble tap mantenido arrastra y la pinza envía Ctrl+rueda.
- Teclado con envío de diferencias de texto y fila de teclas especiales: Ctrl, Alt, Win, Shift, Esc, Tab, flechas y F1–F12.
- Paneles de Media, Apps, Energía y Portapapeles.
- Wake-on-LAN opcional desde el historial, con magic packet a UDP 9.
- Diagnóstico en ambas apps: IPs, interfaz, puerto, RTT, p95, pérdida, último error y avisos de red.
- Icono de bandeja, instancia única, ajustes, QR de emparejamiento, arranque con Windows y regla de firewall documentada.

La interfaz usa **Material Symbols Rounded**. Las dos apps incluyen un subset de 70 iconos en `Resources/Fonts/MaterialSymbolsRounded-LanPad.ttf`, registrado con el alias `MaterialSymbolsRounded`. La hoja de iconografía, el mapa de códigos PUA y el script para regenerar el subset viven en los artefactos de diseño (`specs/001-lanpad/assets/icons/`).

## Requisitos

| Equipo | Requisito |
|---|---|
| PC | Windows 10 build 19041 o posterior, o Windows 11, x64. |
| Móvil | Android 8.0 (API 26) o posterior. |
| Red | Conectividad IPv4 entre los dos equipos. |
| Compilar | .NET SDK 10.0.200 o posterior con workloads `maui`, `maui-windows` y `android`. |
| Ejecutar el receptor publicado | Windows App SDK runtime incluido en la publicación self-contained; no hace falta SDK de .NET. |

No hace falta la misma subred si hay routing entre ambas redes, pero el descubrimiento por broadcast solo alcanza la subred local. En ese caso usa la conexión manual.

## Instalación del receptor

### Desde la publicación

Publica o copia la carpeta completa de `artifacts/receiver` al PC. Ejecuta `LanPad.Receiver.exe`. La app no muestra ventana: aparece un icono en la bandeja del sistema.

```powershell
dotnet publish src/LanPad.Receiver/LanPad.Receiver.csproj `
  -c Release -f net10.0-windows10.0.19041.0 -r win-x64 `
  --self-contained true -p:WindowsPackageType=None `
  -p:WindowsAppSDKSelfContained=true `
  -o artifacts/receiver
```

### Desde el código

```powershell
dotnet build src/LanPad.Receiver/LanPad.Receiver.csproj -c Debug
```

El ejecutable queda en `src/LanPad.Receiver/bin/Debug/net10.0-windows10.0.19041.0/win-x64/`.

## Instalación del móvil

El APK firmado se genera en `artifacts/android/`. Instálalo con:

```powershell
adb install -r artifacts/android/com.lanpad.controller-Signed.apk
```

Si el móvil no tiene depuración USB, copia el APK, ábrelo y permite la instalación de esa fuente. La firma de desarrollo se genera fuera del repositorio; ver [Firma del APK](#firma-del-apk).

### Ejecutar desde el código en un móvil conectado

```powershell
dotnet run --project src/LanPad.Controller/LanPad.Controller.csproj -f net10.0-android
```

Si antes ejecutaste en el emulador, limpia el proyecto. El emulador genera un APK x86_64 y el teléfono suele ser arm64, así que el APK viejo no instala.

```powershell
dotnet clean src/LanPad.Controller/LanPad.Controller.csproj -f net10.0-android -c Debug
```

## Primer arranque y firewall

Al primer arranque, el receptor abre sus ajustes y explica el aviso de firewall. Si Windows pregunta, permite el acceso en redes privadas. Si no aparece el aviso, crea las reglas con PowerShell **como administrador**:

```powershell
netsh advfirewall firewall add rule name="LanPad TCP" dir=in action=allow protocol=TCP localport=47820
netsh advfirewall firewall add rule name="LanPad UDP" dir=in action=allow protocol=UDP localport=47821
```

Puertos:

| Puerto | Protocolo | Uso |
|---|---|---|
| 47820 | TCP | Sesión de control. |
| 47821 | UDP | Descubrimiento. |
| 9 | UDP | Magic packet de Wake-on-LAN, solo si lo usas. |

Si el adaptador está en perfil Público, Windows bloquea la entrada aunque el código sea correcto. LanPad lo detecta y muestra el comando exacto, pero no cambia el perfil ni pide elevación. Ejecútalo tú:

```powershell
Set-NetConnectionProfile -InterfaceIndex <N> -NetworkCategory Private
```

Sustituye `<N>` por el índice que muestra la app. El botón de copiar del aviso copia el comando completo.

## Conectar

1. Abre LanPad en el móvil. El receptor debe estar ejecutándose.
2. Pulsa **Buscar PCs**. La búsqueda dura 3 segundos y repite cada 500 ms. Si no hay respuestas, prueba multicast durante otros 3 segundos.
3. Elige el PC. Si es la primera vez, el PC muestra un PIN de 6 dígitos y abre sus ajustes. Escríbelo en el móvil.
4. También puedes escanear el QR del PC, escribir su IP o nombre de host, o elegir un equipo del historial.

Si el router bloquea broadcast y multicast, la conexión manual sigue funcionando. Si el PC tiene dos adaptadores, usa la IP que muestra la interfaz conectada a tu red.

## Uso

### Touchpad

- Un dedo: mover.
- Tap: clic izquierdo.
- Dos dedos tap: clic derecho.
- Dos dedos arrastrando: scroll.
- Doble tap y mantener: arrastrar; suelta para terminar.
- Pinza: Ctrl+rueda.
- Botón **Toque**: el siguiente tap mueve el cursor a esa posición y hace clic.
- Ajustes del móvil: sensibilidad, aceleración y háptica.

El touchpad agrupa movimientos en un tick de 9 ms y envía como máximo un frame de movimiento por tick.

### Teclado

El campo de texto envía diferencias al PC. Las supresiones se convierten en retroceso. La fila de teclas especiales envía mensajes `Key`; Ctrl, Alt, Win y Shift son one-shot y se aplican a la siguiente tecla. Cuando el teclado blando ocupa la pantalla, usa **Touchpad** u **Ocultar teclado** en la parte superior del panel.

No se capturan eventos del teclado blando de Android: no existen para todas las teclas. Por eso el texto va por `Text` y las teclas especiales por una fila propia.

### Paneles

- **Media**: play/pausa, anterior, siguiente, volumen y silencio. Usa las teclas multimedia del sistema; funciona con VLC, Spotify y la mayoría de reproductores.
- **Apps**: navegador, explorador, bloc de notas, calculadora, ajustes y terminal. Solo se abren identificadores de la lista permitida. Alt+Tab cambia de ventana.
- **Energía**: bloquear, suspender, apagar pantalla, apagar y reiniciar. Pide confirmación en el móvil. Apagar y reiniciar pueden fallar si Windows no concede el privilegio; LanPad no eleva permisos.
- **Portapapeles**: texto del móvil al PC, por partes de 12.000 caracteres. El receptor lo deja en el portapapeles al completar el último trozo.

### Wake-on-LAN

Activa **Mostrar Encender PC** en Ajustes del móvil. Al emparejar se guarda la MAC del PC. El botón aparece en el historial y pide confirmación.

Funciona solo si:

- Wake-on-LAN está activado en la BIOS/UEFI.
- El driver de la tarjeta tiene habilitado el magic packet.
- La tarjeta conserva alimentación en el estado de apagado.
- El móvil puede enviar broadcast o unicast a esa red.

No es magia: si el PC no enciende, el diagnóstico del PC y el manual de la placa son el siguiente paso.

## Red y diagnóstico

LanPad no pregunta si la conexión es Wi‑Fi o Ethernet para decidir el transporte. Enumera IPv4, usa la IP que entra por el socket de descubrimiento y ata los sockets Android a la red Wi‑Fi/Ethernet elegida por `ConnectivityManager`, no a `ActiveNetwork`. Ese detalle evita que una Wi‑Fi sin internet mande el tráfico por los datos móviles.

La pantalla de diagnóstico muestra:

- IPs locales y etiqueta del adaptador.
- Interfaz elegida y puerto.
- RTT actual, p50, p95 y pérdida de pings.
- Último error.
- Ofertas encontradas en el último escaneo.
- Avisos de Wi‑Fi sin internet, firewall Público y posible aislamiento del router.

El aviso de aislamiento aparece cuando el escaneo no encuentra nada y una conexión manual a una IP conocida agota el timeout.

### Adaptadores virtuales

Windows y Android etiquetan como virtuales Hyper‑V, WSL, Docker, TAP de VPN, Tailscale, ZeroTier, Loopback, VMware y VirtualBox. El receptor los separa de la lista principal. El móvil puede usarlos si son el único camino, pero los marca.

### Firewall por adaptador

El receptor ejecuta `Get-NetConnectionProfile` sin elevar y muestra índice, alias y categoría. LanPad no ejecuta `Set-NetConnectionProfile`: ese cambio lo decides tú.

## Seguridad

- El PIN nunca viaja en claro. La clave de emparejamiento se deriva con PBKDF2‑SHA256, 210.000 iteraciones y un salt con los dos nonces. Las cajas usan AES‑GCM con nonce aleatorio y AAD.
- El secreto de 32 bytes se guarda cifrado con DPAPI en Windows y con una clave AES del Android Keystore en el móvil. En disco solo queda el blob protegido.
- Cada frame de sesión lleva un contador de 64 bits y un `seq` de 32 bits. La clave se deriva con HKDF del secreto, el nonce de sesión y el contador. El receptor rechaza repeticiones y retrocesos.
- El bloqueo de PIN es doble: 5 fallos por dispositivo y 10 por IP de origen en un minuto; 60 segundos de espera.
- Una sola sesión de control activa. La segunda recibe `busy`.
- No hay nube, cuentas ni telemetría. El tráfico se queda en la red local.

Limitación honesta: un PIN de 6 dígitos no resiste un atacante que capture el intercambio en la LAN y pruebe el millón de combinaciones con tiempo. PBKDF2 encarece cada intento, pero v1 asume una red local de confianza. No expongas el puerto 47820 a internet.

## Limitaciones

- No se puede inyectar en ventanas elevadas ni en el escritorio seguro de UAC. Windows lo impide por diseño.
- Algunos juegos con antitrampas ignoran `SendInput`. No hay bypass.
- El portapapeles de v1 es solo texto y va del móvil al PC.
- IPv4 solamente. No hay NAT traversal, acceso por internet, VPN como transporte ni IPv6-only.
- No hay transferencia de archivos, streaming, giroscopio ni dictado.
- El modo de teclado **Compatible** usa la distribución activa del PC; si un carácter no se puede convertir, cae a Unicode.
- Apagar y reiniciar usan `ExitWindowsEx`; si el proceso no tiene el privilegio, el receptor devuelve un error y no pide elevación.
- El QR del PC se genera con el PIN vigente. Si caduca, se refresca solo.
- El APK incluido se firma con una clave de desarrollo local, no con una clave de producción. Se publica sin trimming ni AOT para conservar la serialización JSON por reflexión; si activas AOT, añade generadores `JsonSerializerContext`.
- La matriz de red física está pendiente en este entorno; el emulador Android usa NAT y no representa un router real. Los resultados ya verificados están abajo.

## Pruebas

```powershell
dotnet test tests/LanPad.Protocol.Tests/LanPad.Protocol.Tests.csproj -c Debug
```

80 tests en verde. Cubren:

- Framing: round-trip, 65537 bytes, frame truncado, frame partido.
- Mensajes: todos los tipos, UTF‑8 con acentos, campos opcionales.
- Cripto: manipulación GCM, replay, contador retrocedido, dirección reflejada, sesión distinta.
- Pairing: PIN correcto, PIN erróneo, 5 intentos, bloqueo, PIN compartido con QR, rotación, PBKDF2, huella estable.
- Red: varias IPv4, broadcast dirigido, adaptadores virtuales, IP de entrada, límite por IP.
- Utilidades: magic packet, MAC, portapapeles por partes, p95 y pérdida.
- Integración: servidor real en loopback con pairing, reconexión sin PIN, busy, timeout por inactividad y p95 de 50 pings.

### Resultados verificados en este equipo

| Prueba | Resultado |
|---|---|
| p95 loopback con receptor real | 0,46 ms (umbral 30 ms) |
| Descubrimiento UDP real desde otro proceso | Oferta recibida con IP, MAC y flag de firewall |
| Emparejamiento con PIN real | Correcto; dispositivo guardado con secreto DPAPI |
| Reconexión con el secreto guardado | Correcta, sin PIN |
| Texto con acentos por SendInput | Verificado con un cuadro de texto enfocado |
| Portapapeles Windows desde el protocolo | Verificado |
| Tecla multimedia play/pausa | VK_B3 enviada y liberada |
| Touchpad en emulador | El cursor del PC se movió 94×94 px con un swipe |
| Teclado Android → PC | Textos, Ctrl y F1 llegaron como eventos inyectados |
| Instalación del APK firmado | Firma verificada e instalación en emulador correcta |
| Memoria del receptor en reposo | 151 MB privados; **no cumple** el umbral de 120 MB |
| Segundo arranque del receptor | Sale y enfoca los ajustes de la instancia viva |
| QR de ajustes | Generado con `lanpad://pair?ip=…&port=…&pin=…` |

La latencia p95 por cable y Wi‑Fi 5 GHz se mide en la pantalla de diagnóstico del móvil; no se estima.

## Matriz manual de red

Marca cada fila después de probarla en hardware real. Las expectativas están escritas para que un fallo se pueda diagnosticar.

| Escenario | Resultado esperado | Estado |
|---|---|---|
| PC por Ethernet + móvil por Wi‑Fi en el mismo router | Descubre, empareja y controla. | Pendiente de hardware |
| Ambos por cable | Descubre y controla. | Pendiente |
| Ambos por Wi‑Fi | Descubre y controla. | Pendiente |
| PC con Ethernet y Wi‑Fi activos | La oferta anuncia la IP por la que entró el paquete; la otra queda en ajustes. | Pendiente |
| Router con aislamiento de clientes | No descubre; el diagnóstico sugiere aislamiento; la conexión manual también falla con mensaje claro. | Pendiente |
| Red sin DHCP, IP fija | Funciona con IP manual. | Pendiente |
| Red sin salida a internet | El móvil usa la red local y muestra el aviso; no se va por datos móviles. | Pendiente |
| VPN activa en el PC | La interfaz virtual aparece etiquetada; se puede elegir la IP correcta. | Pendiente |
| Perfil Público en Windows | El receptor avisa con el comando exacto; sin cambiarlo no hay conexión entrante. | Verificado en el aviso; pendiente de segundo equipo |
| Suspensión y reanudación | El móvil detecta el silencio, muestra reconexión y vuelve sin PIN. | Pendiente |
| Sesión de 2 horas | Sin fugas, latencia estable, reposo por debajo de 5 KB/s. | Pendiente |
| 200 caracteres con acentos | Llegan completos al PC. | Pendiente de escribir 200 |
| Copiar en el móvil y pegar en el PC | El texto llega al portapapeles. | Verificado con protocolo |
| Play/pausa en VLC o Spotify | Actúa en el reproductor activo. | Tecla verificada; pendiente con reproductor |
| Revocar dispositivo en el PC | La sesión se cierra y el móvil pide emparejar de nuevo. | Pendiente |

## Compilar y publicar

```powershell
dotnet build LanPad.sln -c Debug
dotnet test tests/LanPad.Protocol.Tests/LanPad.Protocol.Tests.csproj -c Debug
```

Receptor unpackaged self-contained:

```powershell
dotnet publish src/LanPad.Receiver/LanPad.Receiver.csproj `
  -c Release -f net10.0-windows10.0.19041.0 -r win-x64 `
  --self-contained true -p:WindowsPackageType=None `
  -p:WindowsAppSDKSelfContained=true `
  -o artifacts/receiver
```

APK de Release, sin firma propia:

```powershell
dotnet publish src/LanPad.Controller/LanPad.Controller.csproj `
  -c Release -f net10.0-android -p:AndroidPackageFormat=apk
```

### Firma del APK

No hay secretos en el repositorio. Genera el keystore fuera de él:

```powershell
$keystore = "$env:USERPROFILE\lanpad-dev.keystore"
keytool -genkeypair -v -keystore $keystore -alias lanpad `
  -keyalg RSA -keysize 2048 -validity 10000 `
  -storepass CAMBIA_ESTO -keypass CAMBIA_ESTO `
  -dname "CN=LanPad Development, O=LanPad"
```

Publica con las propiedades de firma:

```powershell
dotnet publish src/LanPad.Controller/LanPad.Controller.csproj `
  -c Release -f net10.0-android -p:AndroidPackageFormat=apk `
  -p:AndroidKeyStore=true `
  -p:AndroidSigningKeyStore=$keystore `
  -p:AndroidSigningKeyAlias=lanpad `
  -p:AndroidSigningStorePass=CAMBIA_ESTO `
  -p:AndroidSigningKeyPass=CAMBIA_ESTO `
  -o artifacts/android
```

El keystore y las contraseñas no se commitean. Para distribuir de verdad, usa una clave de release guardada en un gestor de secretos y rota la de desarrollo.

## Estructura

```
LanPad.sln
src/LanPad.Protocol/      framing, mensajes, crypto, descubrimiento, servidor y cliente
src/LanPad.Receiver/      MAUI Windows, bandeja, DPAPI, SendInput y paneles
src/LanPad.Controller/    MAUI Android, touchpad, teclado y paneles
tests/LanPad.Protocol.Tests/
```

Los artefactos de Spec‑Driven Development viven fuera de este repositorio, en la carpeta padre `specs/001-lanpad/`: constitución, spec, plan y tareas. Así el repo entregable queda limpio y el contrato sigue auditable.

## Solución de problemas

**El móvil no encuentra el PC.** Comprueba que estáis en la misma subred, que el firewall permite UDP 47821 y que el router no aísla clientes. Prueba la IP manual.

**El PC aparece pero no conecta.** TCP 47820 bloqueado, perfil Público, PC dormido o IP de otro adaptador. Mira el diagnóstico del receptor.

**Conecta y se corta cada pocos segundos.** Otro dispositivo tiene la sesión activa, el heartbeat no pasa o la red cambia de interfaz. Revisa el último error en Diagnóstico.

**El texto no aparece.** La ventana activa puede ser elevada o rechazar `SendInput`. Prueba el bloc de notas; si allí funciona, el problema es la app de destino.

**El portapapeles no se pega.** El receptor necesita que el portapapeles no esté bloqueado. LanPad reintenta, pero un gestor de portapapeles agresivo puede ganar la carrera.

**El QR caduca.** Vuelve a abrir Ajustes en el PC; el PIN y el QR se renuevan.

## Marca

LanPad es un nombre propio. No usa nombres, logotipos, iconos ni diseño de Remote Mouse. El icono es un SVG simple dibujado para este proyecto y las dependencias externas se limitan a las permitidas en la constitución.


