#region License
/* FNA.NetStub - XNA4 Xbox Live Stub DLL
 * Copyright 2019 Ethan "flibitijibibo" Lee
 *
 * Released under the Microsoft Public License.
 * See LICENSE for details.
 */
#endregion

#region Using Statements
using System;
using System.Collections.Generic;

using Microsoft.Xna.Framework.GamerServices;
#endregion

namespace Microsoft.Xna.Framework.Net
{
	public sealed class LocalNetworkGamer : NetworkGamer
	{
		#region Public Properties

		public bool IsDataAvailable
		{
			get
			{
				lock (packetQueue) return packetQueue.Count > 0;
			}
		}

		public SignedInGamer SignedInGamer
		{
			get;
			private set;
		}

		#endregion

		#region Internal Variables

		internal Queue<NetworkSession.NetworkEvent> packetQueue;

		#endregion

		#region Internal Constructor

		internal LocalNetworkGamer(
			SignedInGamer gamer,
			NetworkSession session,
			byte id,
			NetworkMachine machine
		) : base(
			session,
			gamer.Gamertag,
			id,
			machine
		) {
			SignedInGamer = gamer;
			IsGuest = gamer.IsGuest;
			packetQueue = new Queue<NetworkSession.NetworkEvent>();
		}

		#endregion

		#region Internal Methods

		internal void Deliver(NetworkGamer sender, byte[] packet)
		{
			NetworkSession.NetworkEvent evt = new NetworkSession.NetworkEvent()
			{
				Type = NetworkSession.NetworkEventType.PacketSend,
				Gamer = sender,
				Packet = packet
			};
			lock (packetQueue) packetQueue.Enqueue(evt);
		}

		#endregion

		#region Public Methods

		public void EnableSendVoice(NetworkGamer remoteGamer, bool enable)
		{
		}

		public void SendPartyInvites()
		{
		}

		public int ReceiveData(byte[] data, out NetworkGamer sender)
		{
			return ReceiveData(data, 0, out sender);
		}

		public int ReceiveData(byte[] data, int offset, out NetworkGamer sender)
		{
			sender = null;
			NetworkSession.NetworkEvent packet;
			lock (packetQueue)
			{
				if (packetQueue.Count == 0)
				{
					return 0;
				}
				packet = packetQueue.Peek();
				if (packet.Packet.Length > data.Length - offset)
				{
					// XNA: buffer too small - packet stays queued so the caller can retry with a bigger one
					throw new ArgumentException("data");
				}
				packetQueue.Dequeue();
			}
			Array.Copy(packet.Packet, 0, data, offset, packet.Packet.Length);
			sender = packet.Gamer;
			return packet.Packet.Length;
		}

		public int ReceiveData(PacketReader data, out NetworkGamer sender)
		{
			sender = null;
			NetworkSession.NetworkEvent packet;
			lock (packetQueue)
			{
				if (packetQueue.Count == 0)
				{
					return 0;
				}
				packet = packetQueue.Dequeue();
			}
			data.BaseStream.SetLength(0);
			data.BaseStream.Write(packet.Packet, 0, packet.Packet.Length);
			data.BaseStream.Seek(0, System.IO.SeekOrigin.Begin);
			sender = packet.Gamer;
			return packet.Packet.Length;
		}

		public void SendData(byte[] data, SendDataOptions options)
		{
			SendData(data, 0, data.Length, options);
		}

		public void SendData(
			byte[] data,
			int offset,
			int count,
			SendDataOptions options
		) {
			byte[] mem = new byte[count];
			Array.Copy(data, offset, mem, 0, count);
			Session.SendGameData(this, mem, options, null);
		}

		public void SendData(
			byte[] data,
			SendDataOptions options,
			NetworkGamer recipient
		) {
			SendData(data, 0, data.Length, options, recipient);
		}

		public void SendData(
			byte[] data,
			int offset,
			int count,
			SendDataOptions options,
			NetworkGamer recipient
		) {
			if (recipient == null)
			{
				throw new ArgumentNullException("recipient");
			}
			byte[] mem = new byte[count];
			Array.Copy(data, offset, mem, 0, count);
			Session.SendGameData(this, mem, options, recipient);
		}

		public void SendData(PacketWriter data, SendDataOptions options)
		{
			byte[] mem = (data.BaseStream as System.IO.MemoryStream).ToArray();
			data.BaseStream.SetLength(0);
			Session.SendGameData(this, mem, options, null);
		}

		public void SendData(
			PacketWriter data,
			SendDataOptions options,
			NetworkGamer recipient
		) {
			if (recipient == null)
			{
				throw new ArgumentNullException("recipient");
			}
			byte[] mem = (data.BaseStream as System.IO.MemoryStream).ToArray();
			data.BaseStream.SetLength(0);
			Session.SendGameData(this, mem, options, recipient);
		}

		#endregion
	}
}
