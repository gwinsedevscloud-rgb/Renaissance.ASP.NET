package org.ecews.medreach;

import android.content.Context;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.net.RouteInfo;
import android.net.wifi.WifiManager;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.util.LinkedHashSet;
import java.util.Set;

/**
 * Finds the outreach computer, and stays on its Wi-Fi. Android moves to mobile data by itself when a Wi-Fi has no
 * internet, which an outreach Wi-Fi usually has not; the computer is then out of reach although the tablet is connected.
 */
final class Wifi {
    private final ConnectivityManager networks;
    private final WifiManager wifi;
    private volatile Network current;
    private volatile boolean stay;

    Wifi(Context context) {
        networks = context.getSystemService(ConnectivityManager.class);
        wifi = context.getApplicationContext().getSystemService(WifiManager.class);
        NetworkRequest request = new NetworkRequest.Builder()
                .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                .removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                .build();
        networks.registerNetworkCallback(request, new ConnectivityManager.NetworkCallback() {
            @Override
            public void onAvailable(Network network) {
                current = network;
                apply();
            }

            @Override
            public void onLost(Network network) {
                if (network.equals(current)) {
                    current = null;
                    apply();
                }
            }
        });
    }

    /** True while the tablet works with the outreach computer; false for the website, over any connection. */
    void stayOnWifi(boolean value) {
        stay = value;
        apply();
    }

    private synchronized void apply() {
        networks.bindProcessToNetwork(stay ? current : null);
    }

    /** What is near: addresses that answer to the outreach's name, the router, and the ranges this tablet is in. */
    JSONObject near(String code) throws JSONException {
        Set<String> hosts = new LinkedHashSet<>();
        Set<String> ranges = new LinkedHashSet<>();
        Network network = current;
        if (network != null) {
            LinkProperties link = networks.getLinkProperties(network);
            if (link != null) {
                for (LinkAddress address : link.getLinkAddresses()) {
                    if (address.getAddress() instanceof Inet4Address && address.getAddress().isSiteLocalAddress()) {
                        String text = address.getAddress().getHostAddress();
                        ranges.add(text.substring(0, text.lastIndexOf('.') + 1));
                    }
                }

                askNames(network, code, hosts);
                for (RouteInfo route : link.getRoutes()) {
                    // With a Windows hotspot the router is the outreach computer.
                    InetAddress gateway = route.getGateway();
                    if (gateway instanceof Inet4Address && gateway.isSiteLocalAddress()) {
                        hosts.add(gateway.getHostAddress());
                    }
                }
            }
        }

        return new JSONObject().put("hosts", new JSONArray(hosts)).put("networks", new JSONArray(ranges));
    }

    /** Multicast DNS, for tablets whose Android does not know names that end in .local. */
    private void askNames(Network network, String code, Set<String> found) {
        WifiManager.MulticastLock lock = wifi.createMulticastLock("medreach");
        lock.acquire();
        try (DatagramSocket socket = new DatagramSocket()) {
            network.bindSocket(socket);
            InetAddress group = InetAddress.getByName("224.0.0.251");
            long until = System.currentTimeMillis() + 1500;
            String[] names = code.isEmpty() ? new String[]{"medreach.local"} : new String[]{"medreach-" + code.toLowerCase() + ".local", "medreach.local"};
            for (int round = 0; round < 3 && found.isEmpty(); round++) {
                for (String name : names) {
                    byte[] question = question(name);
                    socket.send(new DatagramPacket(question, question.length, group, 5353));
                }

                byte[] room = new byte[1500];
                DatagramPacket packet = new DatagramPacket(room, room.length);
                long stop = Math.min(until, System.currentTimeMillis() + 500);
                while (System.currentTimeMillis() < stop) {
                    socket.setSoTimeout((int) Math.max(1, stop - System.currentTimeMillis()));
                    try {
                        socket.receive(packet);
                    } catch (SocketTimeoutException quiet) {
                        break;
                    }

                    // Only the outreach computer answers to these names. What it is for is asked afterwards.
                    if (packet.getAddress() instanceof Inet4Address && packet.getLength() > 12 && (room[2] & 0x80) != 0) {
                        found.add(packet.getAddress().getHostAddress());
                    }
                }
            }
        } catch (IOException | RuntimeException blocked) {
            // Some Wi-Fi routers block this. The addresses are then tried one by one.
        } finally {
            lock.release();
        }
    }

    private static byte[] question(String name) throws IOException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        out.write(new byte[]{0x4d, 0x52, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0});
        for (String part : name.split("\\.")) {
            byte[] bytes = part.getBytes(StandardCharsets.US_ASCII);
            out.write(bytes.length);
            out.write(bytes);
        }

        // An address (A), answered straight to this tablet.
        out.write(new byte[]{0, 0, 1, (byte) 0x80, 1});
        return out.toByteArray();
    }
}
