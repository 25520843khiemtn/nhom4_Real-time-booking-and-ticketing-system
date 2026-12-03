using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public class ServerNode
    {
        public string Name { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }
        public string Endpoint { get { return Host + ":" + Port; } }

        public override string ToString() { return Name + " (" + Endpoint + ")"; }
    }
}
