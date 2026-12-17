namespace Tweaker.Core.Presentation;

/// <summary>Plain-words notes for network adapter options and device types, so nobody has to guess what a row is.</summary>
public static class SettingHelp
{
    // First match wins, so the narrower names come before the broader ones.
    private static readonly (string Match, string Help)[] Adapter =
    [
        ("Interrupt Moderation", "Groups incoming-data alerts to the processor. Off can lower delay a little but uses more CPU."),
        ("Flow Control", "Lets the adapter and router ask each other to pause when too busy. Off avoids pauses but can drop data."),
        ("Energy-Efficient", "Saves power when the link is quiet. Turning it off can fix random drops or delay spikes."),
        ("Energy Efficient", "Saves power when the link is quiet. Turning it off can fix random drops or delay spikes."),
        ("Green Ethernet", "Saves power on the cable link. Turning it off can fix random drops."),
        ("Power Saving", "Lets the adapter slow down to save power. Off keeps it ready, at the cost of battery."),
        ("Gigabit Lite", "A low-power gigabit mode. Off keeps the normal full-speed mode."),
        ("Selective Suspend", "Lets Windows put an idle adapter to sleep. Off avoids wake-up delays."),
        ("Speed & Duplex", "The cable link speed. Leave on Auto; a wrong choice can cut off the connection."),
        ("Jumbo", "Bigger data packets for file copies on your own network. Only works if every device supports it."),
        ("Large Send Offload", "The adapter splits large uploads so the processor doesn't have to."),
        ("Checksum Offload", "The adapter checks data for errors so the processor doesn't have to. Normally leave on."),
        ("Receive Side Scaling", "Spreads incoming traffic across several CPU cores. Normally leave on."),
        ("RSS", "Controls how incoming traffic is spread across CPU cores."),
        ("Receive Buffers", "Room for data waiting to be handled. More can prevent drops and uses a little memory."),
        ("Transmit Buffers", "Room for data waiting to be sent. More can help busy uploads and uses a little memory."),
        ("Receive Segment Coalescing", "Joins incoming packets to save CPU. It can add a little delay."),
        ("Priority", "Marks some traffic as more urgent, if your router supports it."),
        ("VLAN", "For separated work or business networks. Leave alone at home."),
        ("Wake on", "Lets a network signal wake the PC from sleep. Off stops unwanted wake-ups."),
        ("Wake from", "Lets a network signal wake the PC. Off stops unwanted wake-ups."),
        ("Shutdown Wake", "Lets a network signal turn the PC on after shutdown."),
        ("Magic Packet", "Lets a special signal from another device wake the PC."),
        ("WoWLAN", "Lets a Wi-Fi signal wake the PC from sleep."),
        ("ARP Offload", "The adapter answers basic network questions while the PC sleeps."),
        ("NS Offload", "The adapter answers basic IPv6 questions while the PC sleeps."),
        ("GTK", "Keeps the Wi-Fi password key fresh while the PC sleeps."),
        ("Preferred Band", "Which Wi-Fi band to favour. 5 or 6 GHz is faster; 2.4 GHz reaches further."),
        ("Roaming", "How eagerly Wi-Fi hops to a stronger access point. Low avoids mid-game hops if you don't move."),
        ("Transmit Power", "Wi-Fi signal strength from this PC. Highest helps weak signals."),
        ("MIMO", "Saves power by using fewer Wi-Fi antennas. Off keeps them all working."),
        ("channel bandwidth", "How wide a slice of the airwaves this Wi-Fi band uses. Wider is faster but picks up more interference."),
        ("Channel Width", "How wide a slice of the airwaves Wi-Fi uses. Wider is faster but picks up more interference."),
        ("Throughput Booster", "Sends Wi-Fi data in bursts for speed. It can be unfair to other devices and add delay."),
        ("Packet Coalescing", "Holds back some incoming packets to save power. It can add a little delay."),
        ("802.11", "Which Wi-Fi generation is used. Leave newest on unless an old router has trouble."),
        ("Wireless Mode", "Which Wi-Fi generations are used. A wrong choice can stop it connecting."),
        ("MAC", "The adapter's hardware address. Leave alone unless you have a reason to change it."),
        ("Network Address", "The adapter's hardware address. Leave alone unless you have a reason to change it."),
    ];

    public static string ForAdapterOption(string name) =>
        Adapter.FirstOrDefault(a => name.Contains(a.Match, StringComparison.OrdinalIgnoreCase)).Help
        ?? "A setting from this adapter's driver. Leave it unless its maker says to change it.";

    public static string ForDeviceClass(string pnpClass) => pnpClass switch
    {
        "Display" => "Graphics card: draws everything on screen.",
        "Net" => "Network adapter: your internet connection (Ethernet or Wi-Fi).",
        "USB" => "USB controller: runs the ports your mouse, keyboard and drives plug into.",
        "HDC" => "Drive controller: connects SATA or storage drives.",
        "SCSIAdapter" => "Storage controller: connects drives, often NVMe SSDs.",
        "MEDIA" => "Audio: sound output or input.",
        "AudioEndpoint" => "A speaker, headset or microphone.",
        "System" => "A motherboard part Windows uses behind the scenes. Turning it off can break things.",
        "SecurityDevices" => "Security chip, used for sign-in and encryption.",
        "Bluetooth" => "Bluetooth: wireless controllers, headsets and other accessories.",
        "Camera" or "Image" => "A webcam or scanner.",
        "Monitor" => "A screen.",
        "Printer" or "PrintQueue" => "A printer.",
        "Ports" => "A serial or parallel port for older or hobby hardware.",
        "HIDClass" => "An input device such as a mouse, keypad or controller.",
        "Keyboard" => "A keyboard.",
        "Mouse" => "A mouse or touchpad.",
        "Biometric" => "Fingerprint or face sign-in.",
        "SoftwareDevice" => "A virtual device created by Windows or a program.",
        _ => "",
    };
}
