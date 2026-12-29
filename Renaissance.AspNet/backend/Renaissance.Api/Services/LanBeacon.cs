using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Services;

/// <summary>
/// Lets devices on the outreach Wi-Fi find this computer by name, whatever address it was given: it answers for
/// medreach.local, and for medreach-CODE.local of each running outreach. This is multicast DNS (RFC 6762), which
/// phones, tablets and Windows understand without any setup.
/// </summary>
public sealed class LanBeacon(IServiceScopeFactory scopes, ILogger<LanBeacon> logger) : BackgroundService
{
    private const int Port = 5353;
    private static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(30);

    private readonly HashSet<IPAddress> _joined = [];
    private volatile HashSet<string> _names = ["medreach.local"];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            // Windows listens on this port too, so it is shared.
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            socket.Bind(new IPEndPoint(IPAddress.Any, Port));
        }
        catch (SocketException ex)
        {
            logger.LogWarning(ex, "Tablets cannot find this computer by name. They can still use its address.");
            return;
        }

        await Task.WhenAll(KeepCurrentAsync(socket, stoppingToken), AnswerAsync(socket, stoppingToken));
    }

    /// <summary>Follows changes of Wi-Fi and of the outreaches that are running, and announces them.</summary>
    private async Task KeepCurrentAsync(Socket socket, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(RefreshEvery);
        do
        {
            try
            {
                var locals = Locals().Select(l => l.Address).ToList();
                _joined.IntersectWith(locals);
                foreach (var address in locals.Where(a => !_joined.Contains(a)))
                {
                    try
                    {
                        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, address));
                    }
                    catch (SocketException)
                    {
                        // Already listening there from before the network dropped.
                    }

                    _joined.Add(address);
                }

                var names = await ReadNamesAsync(stoppingToken);
                var isNew = !names.SetEquals(_names);
                _names = names;
                if (isNew)
                {
                    logger.LogInformation("Tablets on this Wi-Fi can find this computer as {Names}.", string.Join(", ", names));
                }

                foreach (var address in locals)
                {
                    foreach (var name in names)
                    {
                        Multicast(socket, address, BuildAnswer(0, null, name, address, false));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "The LAN announcement was skipped.");
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<HashSet<string>> ReadNamesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        var codes = await db.CarePrograms.IgnoreQueryFilters()
            .Where(p => p.TenantId == Tenant.DefaultTenantId && !p.Archived && p.Status == CareProgramStatus.Active && p.ProgramType != CareProgramType.Secondary)
            .Select(p => p.OutreachCode)
            .ToListAsync(cancellationToken);
        return [.. codes.Select(c => $"medreach-{c.ToLowerInvariant()}.local"), "medreach.local"];
    }

    private async Task AnswerAsync(Socket socket, CancellationToken stoppingToken)
    {
        var buffer = new byte[1500];
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var received = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), stoppingToken);
                var from = (IPEndPoint)received.RemoteEndPoint;
                if (Near(from.Address) is not { } local)
                {
                    continue;
                }

                foreach (var question in ReadQuestions(buffer.AsSpan(0, received.ReceivedBytes)))
                {
                    if (!_names.Contains(question.Name))
                    {
                        continue;
                    }

                    // A simple resolver asks from its own port and wants the reply there, with its question repeated.
                    var simple = from.Port != Port;
                    var answer = BuildAnswer(simple ? question.Id : (ushort)0, simple ? question.Type : null, question.Name, local, question.Type == TypeAaaa);
                    if (simple || question.WantsDirect)
                    {
                        await socket.SendToAsync(answer, SocketFlags.None, from, stoppingToken);
                    }

                    if (!simple)
                    {
                        Multicast(socket, local, answer);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException or IndexOutOfRangeException)
            {
                // A damaged message, or a device that left. The next one is still answered.
            }
        }
    }

    private static void Multicast(Socket socket, IPAddress local, byte[] message)
    {
        lock (socket)
        {
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            socket.SendTo(message, new IPEndPoint(Group, Port));
        }
    }

    // ----- Addresses -----

    private static IEnumerable<(IPAddress Address, IPAddress Mask)> Locals()
        => NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => (a.Address, a.IPv4Mask));

    /// <summary>This computer's own address on the network the question came from.</summary>
    private static IPAddress? Near(IPAddress remote)
    {
        static uint Number(IPAddress address) => BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
        return Locals().Where(l => (Number(l.Address) & Number(l.Mask)) == (Number(remote) & Number(l.Mask))).Select(l => l.Address).FirstOrDefault();
    }

    // ----- Messages -----

    private const ushort TypeA = 1, TypeAaaa = 28, TypeNsec = 47, TypeAny = 255;

    public readonly record struct Question(ushort Id, string Name, ushort Type, bool WantsDirect);

    /// <summary>The address questions in a message. Answers from other devices give none.</summary>
    public static List<Question> ReadQuestions(ReadOnlySpan<byte> message)
    {
        var questions = new List<Question>();
        if (message.Length < 12 || (message[2] & 0x80) != 0)
        {
            return questions;
        }

        var id = BinaryPrimitives.ReadUInt16BigEndian(message);
        var count = BinaryPrimitives.ReadUInt16BigEndian(message[4..]);
        var at = 12;
        for (var n = 0; n < count; n++)
        {
            var name = new StringBuilder();
            while (at < message.Length && message[at] != 0)
            {
                // A shortened name can only point back at an earlier question, which is never ours to read twice.
                var length = message[at];
                if (length > 63 || at + 1 + length > message.Length)
                {
                    return questions;
                }

                name.Append(name.Length > 0 ? "." : string.Empty).Append(Encoding.ASCII.GetString(message.Slice(at + 1, length)));
                at += length + 1;
            }

            if (at + 5 > message.Length)
            {
                return questions;
            }

            var type = BinaryPrimitives.ReadUInt16BigEndian(message[(at + 1)..]);
            var kind = BinaryPrimitives.ReadUInt16BigEndian(message[(at + 3)..]);
            at += 5;
            if (type is TypeA or TypeAaaa or TypeAny)
            {
                questions.Add(new Question(id, name.ToString().ToLowerInvariant(), type, (kind & 0x8000) != 0));
            }
        }

        return questions;
    }

    /// <param name="repeat">The question's type, for simple resolvers that need it repeated.</param>
    /// <param name="onlyOld">Asked for an IPv6 address: say at once that there is none, so the device does not wait.</param>
    public static byte[] BuildAnswer(ushort id, ushort? repeat, string name, IPAddress address, bool onlyOld)
    {
        var message = new List<byte>();
        void Add(int value) => message.AddRange([(byte)(value >> 8), (byte)value]);
        void AddName()
        {
            foreach (var part in name.Split('.'))
            {
                message.Add((byte)part.Length);
                message.AddRange(Encoding.ASCII.GetBytes(part));
            }

            message.Add(0);
        }

        // To simple resolvers the record must look like ordinary DNS: no "replace what you know" mark, short life.
        void AddRecord(int type)
        {
            AddName();
            Add(type);
            Add(repeat is null ? 0x8001 : 1);
            Add(0);
            Add(repeat is null ? 120 : 10);
        }

        Add(id);
        Add(0x8400);
        Add(repeat is null ? 0 : 1);
        Add(onlyOld ? 2 : 1);
        Add(0);
        Add(0);
        if (repeat is { } type)
        {
            AddName();
            Add(type);
            Add(1);
        }

        AddRecord(TypeA);
        Add(4);
        message.AddRange(address.GetAddressBytes());
        if (onlyOld)
        {
            AddRecord(TypeNsec);
            Add(name.Length + 2 + 3);
            AddName();
            message.AddRange([0, 1, 0x40]);
        }

        return [.. message];
    }
}
