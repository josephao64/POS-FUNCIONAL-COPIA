package gt.com.sistemi.sunmi;

import android.app.Activity;
import android.app.PendingIntent;
import android.content.Intent;
import android.hardware.usb.*;
import android.bluetooth.*;
import android.net.Uri;
import android.os.*;
import android.webkit.*;
import android.widget.Toast;
import com.sunmi.peripheral.printer.*;
import java.io.*;
import java.net.*;
import java.util.UUID;
import java.util.concurrent.*;
import org.json.*;

public class MainActivity extends Activity {
    private static final String SITE = "https://rest.sistemi.com.gt";
    private final ExecutorService jobs = Executors.newSingleThreadExecutor();
    private final ScheduledExecutorService timer = Executors.newSingleThreadScheduledExecutor();
    private volatile SunmiPrinterService printer;
    private WebView web;
    private final InnerPrinterCallback callback = new InnerPrinterCallback() {
        protected void onConnected(SunmiPrinterService service) { printer = service; }
        protected void onDisconnected() { printer = null; }
    };

    private boolean trusted(String url) {
        return url != null && url.startsWith(SITE + "/");
    }

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        web = new WebView(this);
        setContentView(web);
        web.setOnApplyWindowInsetsListener((view, insets) -> {
            view.setPadding(insets.getSystemWindowInsetLeft(), insets.getSystemWindowInsetTop(),
                insets.getSystemWindowInsetRight(), insets.getSystemWindowInsetBottom());
            return insets;
        });
        web.getSettings().setJavaScriptEnabled(true);
        web.getSettings().setDomStorageEnabled(true);
        web.getSettings().setAllowFileAccess(false);
        web.getSettings().setAllowContentAccess(false);
        web.getSettings().setUserAgentString(web.getSettings().getUserAgentString() + " SistemiAndroid/2");
        web.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view, String url) { return !trusted(url); }
        });
        web.setWebChromeClient(new WebChromeClient() {
            @Override public boolean onJsPrompt(WebView view, String url, String message, String data, JsPromptResult result) {
                if (!"sistemi-print".equals(message) || !trusted(url) || !trusted(view.getUrl())) return false;
                String path = Uri.parse(url).getPath();
                try {
                    JSONObject request = new JSONObject(data);
                    if (request.optBoolean("devices") && path.startsWith("/configuracion-comprobantes")) {
                        result.confirm(devices().toString());
                    } else if (path.equals("/pos") || path.startsWith("/pos/") || path.startsWith("/configuracion-comprobantes")) {
                        String target = request.getString("target");
                        String text = request.getString("text").replaceAll("[\\p{Cntrl}&&[^\\n]]", "");
                        if (text.length() > 32000 || text.trim().isEmpty()) throw new IOException();
                        String label = request.optString("kind").equals("sales") ? "Ticket" : "Comanda";
                        jobs.execute(() -> send(target, text, label));
                        result.confirm("queued");
                    } else result.cancel();
                } catch (Exception ex) { result.cancel(); }
                return true;
            }
        });
        try { InnerPrinterManager.getInstance().bindService(this, callback); }
        catch (Exception ex) { printer = null; }
        web.loadUrl(SITE + "/cuenta/ingresar");
    }

    private JSONObject devices() throws Exception {
        JSONObject devices = new JSONObject();
        if (printer != null) devices.put("sunmi", "SUNMI integrada");
        for (UsbDevice device : usbPrinters()) {
            String id = usbId(device);
            devices.put(id, "USB · " + device.getProductName() + " (" + id + ")");
        }
        if (Build.VERSION.SDK_INT >= 31 && checkSelfPermission("android.permission.BLUETOOTH_CONNECT") != 0) {
            requestPermissions(new String[]{"android.permission.BLUETOOTH_CONNECT"}, 1);
            return devices;
        }
        BluetoothAdapter adapter = BluetoothAdapter.getDefaultAdapter();
        if (adapter != null && adapter.isEnabled()) {
            for (BluetoothDevice device : adapter.getBondedDevices())
                devices.put(device.getAddress(), device.getName() + " · " + device.getAddress());
        }
        return devices;
    }

    private String usbId(UsbDevice device) {
        return "usb:" + device.getVendorId() + ":" + device.getProductId();
    }

    private UsbEndpoint output(UsbInterface iface) {
        if (iface.getInterfaceClass() != UsbConstants.USB_CLASS_PRINTER) return null;
        for (int i = 0; i < iface.getEndpointCount(); i++) {
            UsbEndpoint ep = iface.getEndpoint(i);
            if (ep.getDirection() == UsbConstants.USB_DIR_OUT &&
                    ep.getType() == UsbConstants.USB_ENDPOINT_XFER_BULK) return ep;
        }
        return null;
    }

    private java.util.List<UsbDevice> usbPrinters() {
        java.util.List<UsbDevice> list = new java.util.ArrayList<>();
        UsbManager usb = (UsbManager)getSystemService(USB_SERVICE);
        if (usb != null) for (UsbDevice device : usb.getDeviceList().values()) {
            for (int i = 0; i < device.getInterfaceCount(); i++) {
                if (output(device.getInterface(i)) != null) { list.add(device); break; }
            }
        }
        return list;
    }

    private void printUsb(String target, String text) throws IOException {
        UsbManager usb = (UsbManager)getSystemService(USB_SERVICE);
        UsbDevice selected = null;
        for (UsbDevice device : usbPrinters()) {
            if (!target.equals(usbId(device))) continue;
            if (selected != null) {
                notice("Hay dos impresoras USB del mismo modelo. Conecta una por red o Bluetooth.");
                return;
            }
            selected = device;
        }
        if (selected == null) throw new IOException();
        if (!usb.hasPermission(selected)) {
            Intent intent = new Intent(getPackageName() + ".USB_PERMISSION").setPackage(getPackageName());
            usb.requestPermission(selected, PendingIntent.getBroadcast(this, 0, intent, PendingIntent.FLAG_IMMUTABLE));
            notice("Autoriza el uso de USB y vuelve a imprimir el documento pendiente.");
            return;
        }
        UsbDeviceConnection connection = usb.openDevice(selected);
        if (connection == null) throw new IOException();
        try {
            for (int i = 0; i < selected.getInterfaceCount(); i++) {
                UsbInterface iface = selected.getInterface(i);
                UsbEndpoint ep = output(iface);
                if (ep == null || !connection.claimInterface(iface, true)) continue;
                try {
                    ByteArrayOutputStream buffer = new ByteArrayOutputStream();
                    write(buffer, text);
                    byte[] bytes = buffer.toByteArray();
                    int pos = 0;
                    while (pos < bytes.length) {
                        int count = connection.bulkTransfer(ep, bytes, pos, Math.min(4096, bytes.length - pos), 5000);
                        if (count <= 0) throw new IOException();
                        pos += count;
                    }
                    notice("Documento enviado por USB");
                    return;
                } finally { connection.releaseInterface(iface); }
            }
            throw new IOException();
        } finally { connection.close(); }
    }

    private void send(String target, String text, String label) {
        try {
            if (target.startsWith("usb:")) { printUsb(target, text); return; }
            if (target.equals("sunmi")) {
                SunmiPrinterService service = printer;
                if (service == null || service.updatePrinterState() != 1) throw new IOException();
                service.printText(text + "\n\n\n\n", null);
            } else if (BluetoothAdapter.checkBluetoothAddress(target)) {
                BluetoothDevice device = BluetoothAdapter.getDefaultAdapter().getRemoteDevice(target);
                if (device.getBondState() != BluetoothDevice.BOND_BONDED) throw new IOException();
                try (BluetoothSocket socket = device.createRfcommSocketToServiceRecord(
                        UUID.fromString("00001101-0000-1000-8000-00805F9B34FB"))) {
                    ScheduledFuture<?> limit = timer.schedule(() -> {
                        try { socket.close(); } catch (IOException ignored) {}
                    }, 12, TimeUnit.SECONDS);
                    try { socket.connect(); write(socket.getOutputStream(), text); }
                    finally { limit.cancel(false); }
                }
            } else {
                if (!target.matches("[0-9]{1,3}(\\.[0-9]{1,3}){3}")) throw new IOException();
                InetAddress address = InetAddress.getByName(target);
                if (!address.isSiteLocalAddress()) throw new IOException();
                try (Socket socket = new Socket()) {
                    socket.connect(new InetSocketAddress(address, 9100), 5000);
                    write(socket.getOutputStream(), text);
                }
            }
            notice(label + " enviado a " + target);
        } catch (Exception ex) {
            notice(label + " sin confirmar en " + target + ". Revisa papel y conexión antes de reimprimir.");
        }
    }

    private void write(OutputStream stream, String text) throws IOException {
        stream.write(new byte[]{27,64});
        stream.write(java.text.Normalizer.normalize(text, java.text.Normalizer.Form.NFD)
            .replaceAll("\\p{M}", "").getBytes("US-ASCII"));
        stream.write(new byte[]{10,10,10,10,29,86,0});
        stream.flush();
    }

    private void notice(String message) {
        runOnUiThread(() -> Toast.makeText(this, message, Toast.LENGTH_LONG).show());
    }

    @Override public void onBackPressed() {
        if (web.canGoBack()) web.goBack(); else super.onBackPressed();
    }

    @Override protected void onDestroy() {
        try { InnerPrinterManager.getInstance().unBindService(this, callback); } catch (Exception ignored) {}
        web.destroy();
        jobs.shutdown();
        timer.shutdown();
        super.onDestroy();
    }
}
