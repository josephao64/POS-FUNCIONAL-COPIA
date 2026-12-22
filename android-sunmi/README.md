# Impresión Android

La app abre https://rest.sistemi.com.gt y requiere publicar las vistas y scripts del POS y de Comprobantes en ese dominio. Usa WebView con almacenamiento por origen. El administrador configura cada sucursal en la misma terminal, en Administración > Configuración de comprobantes > Regla general. Al borrar los datos de la app se pierde esa selección.

Caja y cocina permiten seleccionar por separado la integrada SUNMI o una externa ESC/POS de red local (TCP 9100), Bluetooth SPP vinculada o USB clase impresora con salida bulk. En USB se requiere modo host y permiso de Android. Dos equipos USB con el mismo fabricante y modelo requieren usar otra conexión para uno de ellos. Cocina recibe los lotes devueltos al navegador por el servidor. Configurar Cocina, áreas e impresoras con Ambos, origen POS y modo Navegador. Se respetan destinos directos por área y producto. En mesas la preparación se imprime al enviar. El envío a impresora no confirma salida física. Ante un error revisar el papel antes de reimprimir.

## Compilación en Windows

Desde la raíz, con PowerShell 7 y JDK 17, preparar en output/sunmi-build los siguientes paquetes:

- Plataforma Android 35 (platform-35_r02.zip de dl.google.com/android/repository), extraída en android-35.
- Build Tools 35 (build-tools_r35_windows.zip del mismo repositorio), extraídas en android-15.
- Extraer classes.jar de com.sunmi:printerlibrary:1.0.18 (AAR de Maven Central) en lib/classes.jar.

Ejecutar ./android-sunmi/build.ps1. Genera output/SISTEMI-Android.apk con firma local. Para actualizaciones conservar la clave de firma de la cuenta Windows y su contraseña protegida por DPAPI fuera de Git. Ejecutar node backend/scripts/test-sunmi.cjs y node backend/scripts/test-pos-para-llevar.cjs. En el equipo comprobar Probar ticket y Probar comanda antes de usar la caja.
