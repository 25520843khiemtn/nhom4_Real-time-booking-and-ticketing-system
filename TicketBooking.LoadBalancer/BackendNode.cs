using System.Threading;

namespace TicketBooking.LoadBalancer
{
    public class BackendNode
    {
        public string Name { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }

        private volatile bool _isAlive;
        public bool IsAlive
        {
            get { return _isAlive; }
            set { _isAlive = value; }
        }

        private int _activeConnections;
        private long _totalHandledConnections;
        private long _lastProbeMs = -1;

        public int ActiveConnections
        {
            get { return Volatile.Read(ref _activeConnections); }
        }

        public long TotalHandledConnections
        {
            get { return Interlocked.Read(ref _totalHandledConnections); }
        }

        public long LastProbeMs
        {
            get { return Interlocked.Read(ref _lastProbeMs); }
        }

        public BackendNode(string name, string host, int port)
        {
            Name = name;
            Host = host;
            Port = port;
            _isAlive = true;
        }

        public void IncrementConnections()
        {
            Interlocked.Increment(ref _activeConnections);
            Interlocked.Increment(ref _totalHandledConnections);
        }

        public void DecrementConnections()
        {
            // CAS loop đảm bảo ActiveConnections không bao giờ giảm âm (< 0)
            while (true)
            {
                int current = Volatile.Read(ref _activeConnections);
                if (current <= 0)
                    return;
                if (Interlocked.CompareExchange(ref _activeConnections, current - 1, current) == current)
                    return;
            }
        }

        public void RecordProbeLatency(long elapsedMs)
        {
            Interlocked.Exchange(ref _lastProbeMs, elapsedMs < 0 ? -1 : elapsedMs);
        }

        public override string ToString()
        {
            return $"{Name} ({Host}:{Port})";
        }
    }
}