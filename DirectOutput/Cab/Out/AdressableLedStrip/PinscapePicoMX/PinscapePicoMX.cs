// Pinscape Pico MX Controller
//
// This implements an MX (LED Strip) controller for Pinscape Pico devices.
//
// This controller object is essentially a helper object for the main Pinscape
// Pico controller class (DirectOutput.Cab.Out.PSPico.PinscapePico).  The main
// controller class creates an instance of the Pinscape Pico MX controller
// during its own auto-configuration, and directs us to auto-configure.  This
// class isn't visible to the USER at all - the user doesn't see this as a
// separate device in the DOF Config Tool, DOF XML files, etc.  As far as the
// user is concerned, there's only a unified Pinscape Pico device.
//
// The reason that we use a separate helper object for the MX devices is that
// it lets us separate the USB updates for our scalar devices (the regular
// output ports, where each output controls a single physical device) from
// those for our LED strips.  We use different Pinscape Feedback Controller
// API calls for the two types, so it simplifies our implementation of
// UpdateOutputs() to have one UpdateOutputs() for scalar devices and a
// separate UpdateOutputs() on a separate class for the LED strips.  The
// separation also improves efficiency somewhat: DOF always updates the whole
// set of outputs for a given Controller instance when any port is touched,
// so if we combined all devices into one Controller instance, we'd have to
// scan the LEDs for changes every time a scalar port gets updated.  The
// LED strips can have very large numbers of ports, so it's better to keep
// the scalar devices in a separate set, where we only have to scan that
// smaller group of ports when one of those ports changes.
//
// This code is modeled loosely on the corresponding Dude's Cab code,
// which has the great improvement over previous WS2812 controllers that
// it auto-configures the LED strip layout information from config data
// stored on the device, eliminating the need for the user to hand-edit
// the DOF XML cabinet config file.  It makes a lot more sense to store
// this data on the device.  Out implementation has an important difference
// in approach from Dude's Cab that's worth pointing out, though.  The
// Dude's Cab code creates a USER-VISIBLE device in the WS2812 controller
// range, LedWiz-equivalent unit 30-39.  So the user sees TWO devices in
// the DOF Config Tool for the Dude's Cab unit - one for the Dude's Cab
// unit itself, and a second in the 30-39 WS2812 section.  Pinscape Pico
// merges the two under the single Pinscape Pico device in the Config
// Tool appearance.  We accomplish this simply by NOT enrolling an
// LedWiz Equivalent for the MX helper object, and instead enrolling
// all of the LedWizEquivalentOutput port objects for the MX controller
// under the MAIN PinscapePico controller's LedWiz Equivalent.  That
// might seem perplexing at first glance, but it works because the DOF
// Configurator searches the LedWizEquivalentOutput set by PORT NUMBER
// *AND* TYPE - so it's fine for a given LedWizEquivalent unit to
// contain two LWEO ports with the same port number, as long as they
// have different types (one scalar, one MX).


using DirectOutput.Cab.Out.PSPico;
using DirectOutput.Cab.Toys;
using DirectOutput.Cab.Toys.Hardware;
using DirectOutput.Cab.Toys.Layer;
using DirectOutput.Cab.Toys.LWEquivalent;
using DirectOutput.Cab.Toys.Virtual;
using DirectOutput.FX;
using DirectOutput.General;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Remoting.Messaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using System.Xml.Serialization;
using static DirectOutput.Cab.Out.AdressableLedStrip.UMXDevice;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;

namespace DirectOutput.Cab.Out.AdressableLedStrip
{
	/// <summary>
	/// PinscapePicoMX acts as an LED Strip controller for Pinscape Pico devices.
	/// It automatically builds the cabinet toy list based on configuration data
	/// stored on the Pico, so there's no need for the user to hand-edit the DOF
	/// cabinet configuration XML file.
	/// </summary>
	public class PinscapePicoMX : OutputControllerCompleteBase
	{
		/// <summary>
		/// Initialize a new instance with a given unit number.
		/// </summary>
		public PinscapePicoMX(int Number)
		{
			this.Number = Number;
		}

		// default constructor is required for documentation builder
		public PinscapePicoMX()
		{
		}

		// unit number
		private object NumberUpdateLocker = new object();
		private int _Number = -1;

		/// <summary>
		/// Get or set the controller unit number.
		/// </summary>
		public int Number
		{
			get { return _Number; }
			set
			{
				lock (NumberUpdateLocker)
				{
					// only update the number if it's changing
					if (_Number != value)
					{
						// If the name is unassigned or in the default format for the OLD unit number,
						// update it to match the new unit number.  Don't update it if it already has
						// a name not matching the default format, since it must have been explicitly
						// assigned.
						if (Name.IsNullOrWhiteSpace() || Name == "PinscapePicoMX {0:00}".Build(_Number))
							Name = "PinscapePicoMX {0:00}".Build(value);
					}

					// set the new unit number
					_Number = value;
				}
			}
		}

		protected override void ConnectToController()
		{
			DisconnectFromController();
		}

		protected override void DisconnectFromController()
		{
			// log timing statistics
			LogTimingStats();

			// Send an ALL OFF via the regular Pinscape interface
			Device.AllOff(true);
		}

		protected override int GetNumberOfConfiguredOutputs()
		{
			return numOutputs;
		}

		// update pacing
		long lastUpdateStartTime = 0;
		protected int deviceRefreshCycleTimeMs = 16;

		// Number of configured outputs.  This is the total number of color
		// channels, 3 per LED, for all of the grids combined.
		int numOutputs = 0;

		// MX port list  This represents one configured grid on the device.
		// Pinscape exposes logical grids, which it maps to physical LED
		// strip ports on the device side.  We just need to address the
		// grid as a contiguous array of (width x height) ports.
		class MXPort
		{
			public byte configIndex;		// Pinscape configuration index
			public int dofPort;				// DOF port number for the MX effect
			public int firstOutputIndex;	// index in the linear output array of the first output
			public int width;				// number of LEDs in each row
			public int height;				// number of rows
		};
		List<MXPort> mxPorts = new List<MXPort>();

		// Individual Pinscape LED output port
		class LedPort
		{
			public byte configIndex;        // Pinscape MX configuration index
			public int ledNum;              // LED index within this configuration item
		}
		LedPort[] ledPorts = new LedPort[0];

		protected override void UpdateOutputs(byte[] newOutputValues)
		{
			double dt = TimeSpan.FromTicks(Stopwatch.GetTimestamp() - lastUpdateStartTime).TotalMilliseconds;
			if (dt >= deviceRefreshCycleTimeMs)
			{
				// update the start time
				lastUpdateStartTime = Stopwatch.GetTimestamp();

				// send the data
				if (SendUpdateOutputs(newOutputValues))
				{
					// updates were sent - collect statistics
					numUpdateCycles += 1;
					var sendTime = TimeSpan.FromTicks(Stopwatch.GetTimestamp() - lastUpdateStartTime);
					cumulativeSendTime += sendTime;
					if (sendTime > maxSendTime)
						maxSendTime = sendTime;
				}
			}
			else
			{
				Thread.Sleep((int)(deviceRefreshCycleTimeMs - dt));
			}
		}

		// Timing statistics for USB transmissions
		TimeSpan cumulativeSendTime = TimeSpan.Zero;
		TimeSpan maxSendTime = TimeSpan.Zero;
		UInt64 numUpdateCycles = 0;
		UInt64 numUpdateRequests = 0;
		UInt64 cumulativeUpdateBytes = 0;

		// Log timing statistics
		void LogTimingStats()
		{
			if (numUpdateCycles != 0)
			{
				double avgTime = cumulativeSendTime.TotalMilliseconds / numUpdateCycles;
				ulong avgReqBytes = cumulativeUpdateBytes / numUpdateRequests;
				Log.Write($"PinscapePicoMX {Name}: "
					+ $"{numUpdateRequests} USB requests sent in {numUpdateCycles} update cycles, "
					+ $"average request size {avgReqBytes} bytes, "
					+ $"average send time per cycle {avgTime:F2} ms, "
					+ $"longest send time {maxSendTime.TotalMilliseconds:F2} ms");
			}
		}

		// staging struct for figuring value updates
		class UpdateItem
		{
			public byte configIndex;	// Pinscape MX config index
			public int firstLed;		// first LED of the update
			public int lastLed;			// last LED of the update
			public List<int> rgb;		// RGB values 

			// Is this a repeating record?  If this record represents
			// more than one LED, and it only has one RGB value entry,
			// the RGB value is repeated by all of the entries.
			public bool IsRepeating(bool resultIfSingle)
			{
				return lastLed == firstLed ? resultIfSingle : rgb.Count == 1;
			}

			// number of LEDs this update affects
			public int Count() { return lastLed - firstLed + 1; }
		}

		protected bool SendUpdateOutputs(byte[] newOutputValues)
		{
			// log it for debugging, if desired
			//LogMXUpdate(newOutputValues);
			//LogMXDeltas(newOutputValues);

			// Figure the number of ports to scan.  Use the smaller of the
			// number of values the caller sent, or the number of ports we
			// actually have; and then truncate to a multiple of 3, since
			// our ports always come in RGB triplets.
			int n = ((Math.Min(newOutputValues.Length, numOutputs)) / 3) * 3;

			// build the update list
			List<UpdateItem> updates = new List<UpdateItem>();
			UpdateItem lastUpdate = null;
			for (int iNew = 0, iLast = 0; iNew < n; iNew += 3, ++iLast)
			{
				// figure this RGB value
				int rgb = (newOutputValues[iNew] << 16) | (newOutputValues[iNew + 1] << 8) | (newOutputValues[iNew + 2]);

				// check for a delta
				if (rgb != lastOutputValuesSent[iLast])
				{
					// If this is the next LED in the same Pinscape MX
					// port as the last item, we might be able to combine
					// this into the previous update.
					bool combine = false;
					var ledPort = ledPorts[iLast];
					if (lastUpdate != null
						&& ledPort.configIndex == lastUpdate.configIndex
						&& ledPort.ledNum == lastUpdate.lastLed + 1)
					{
						// It's the next LED in sequence.  Check to see
						// if we're repeating the last value.
						if (rgb == lastUpdate.rgb.Last())
						{
							// We're repeating the last value.  If the
							// previous record is ALREADY a repeating item,
							// OR it only has one entry, we can simply
							// combine the new item into the last one by
							// increasing the repeat count.  Otherwise,
							// it's always at least as efficient (in terms
							// of USB message length) to end the prior
							// record, break off its last item, and add
							// a new repeating record.
							if (lastUpdate.IsRepeating(true))
							{
								// it's already repeating, so just add the
								// new LED to the repeat set
								lastUpdate.lastLed = ledPort.ledNum;
								combine = true;
							}
							else
							{
								// It's not repeating, so remove the last
								// LED from that record, and create a new
								// repeating record starting at the prior
								// LED, with two entries.
								lastUpdate.lastLed -= 1;
								lastUpdate = new UpdateItem
								{
									configIndex = ledPort.configIndex,
									firstLed = ledPort.ledNum - 1,
									lastLed = ledPort.ledNum,
									rgb = new List<int> { rgb },
								};
								updates.Add(lastUpdate);
								combine = true;
							}
						}
						else
						{
							// This is distinct from the last value.  If
							// the last record is single or isn't repeating,
							// simply add the new LED to its contiguous set
							// of unique updates.  Otherwise, we must start
							// a new record.  We also have to start a new
							// record when we reach 19 values in the update,
							// since there's not room in the HID message
							// for more than that in a single message.
							if (!lastUpdate.IsRepeating(false) && lastUpdate.Count() < 19)
							{
								// it's a non-repeating record, so we can
								// just add another LED
								lastUpdate.rgb.Add(rgb);
								lastUpdate.lastLed += 1;
								combine = true;
							}
						}
					}

					// If we didn't combine this update into the last one,
					// start a new update record.
					if (!combine)
					{
						lastUpdate = new UpdateItem
						{
							configIndex = ledPort.configIndex,
							firstLed = ledPort.ledNum,
							lastLed = ledPort.ledNum,
							rgb = new List<int> { rgb }
						};
						updates.Add(lastUpdate);
					}
				}

				// update the value in the last-sent array
				lastOutputValuesSent[iLast] = rgb;
			}

			// Convert the update items into protocol messages.
			var data = new byte[62];
			data.Fill<byte>(0);
			var dataIndex = 0;
			var curConfigIndex = -1;
			int baseLed = 0;
			foreach (var update in updates)
			{
				// start a new USB message when changing config index
				if (update.configIndex != curConfigIndex)
				{
					// flush the previous message if present
					if (dataIndex != 0)
					{
						SendMXUpdateMessage(data, dataIndex);
						data.Fill<byte>(0);
					}

					// start the new message
					data[0] = update.configIndex;
					dataIndex = 1;
					baseLed = 0;
				}

				// figure the size of this message
				int ledDelta = update.firstLed - baseLed;
				int len =
					(ledDelta < 128 ? 1 : 2)									// first LED field
					+ (update.Count() < 63 ? 1 : 2)								// count field
					+ (update.IsRepeating(false) ? 3 : update.Count() * 3);		// values

				// figure available space in the current packet
				int rem = data.Length - dataIndex;
				if (len > rem)
				{
					// no space left - flush the current packet
					SendMXUpdateMessage(data, dataIndex);
					//LogMXMessage(data, dataIndex);

					// start a new one
					data.Fill<byte>(0);
					data[0] = update.configIndex;
					dataIndex = 1;

					// reset the base LED and recalculate the delta
					baseLed = 0;
					ledDelta = update.firstLed - baseLed;
				}

				// build the message
				// set the LED number
				if (ledDelta < 128)
				{
					// LED 0-127 takes one byte, high bit zero
					data[dataIndex++] = (byte)ledDelta;
				}
				else
				{
					// LED 128-32767 takes two bytes, high bit set in first byte
					data[dataIndex++] = (byte)((ledDelta & 0x7F) | 0x80);
					data[dataIndex++] = (byte)((ledDelta >> 7) & 0xFF);
				}

				// set the count
				int cnt = update.Count();
				int repeating = update.IsRepeating(false) ? 0x80 : 0x00;
				if (cnt < 63)
				{
					// count 1-63 takes one byte
					data[dataIndex++] = (byte)(cnt | repeating);
				}
				else
				{
					// count 64-16383 takes two bytes, with bit 0x40 set in first
					// byte to flag the long count
					data[dataIndex++] = (byte)((cnt & 0x3F) | repeating | 0x80);
					data[dataIndex++] = (byte)((cnt >> 6) & 0xFF);
				}

				// add the RGB values
				foreach (var rgb in update.rgb)
				{
					data[dataIndex++] = (byte)((rgb >> 16) & 0xFF);
					data[dataIndex++] = (byte)((rgb >> 8) & 0xFF);
					data[dataIndex++] = (byte)((rgb) & 0xFF);
				}

				// set the new base LED to the last LED of this set
				baseLed = update.firstLed + cnt - 1;
			}

			// flush the last update
			if (dataIndex != 0)
			{
				SendMXUpdateMessage(data, dataIndex);
				//LogMXMessage(data, dataIndex);
			}

			// return true if there were any updates to send
			return updates.Count != 0;
		}

		// Send an MX message
		void SendMXUpdateMessage(byte[] data, int bytesUsed)
		{
			// send the message
			Device.DeviceRequest("SET MX LEDS", 0x40, data);

			// count it for the statistics
			numUpdateRequests += 1;
			cumulativeUpdateBytes += (uint)bytesUsed;

			// log it (uncomment for debugging)
			//LogMXMessage(data, bytesUsed);
		}

		// log an MX value update for debugging
		void LogMXUpdate(byte[] newValues)
		{
			StringBuilder s = new StringBuilder();
			s.Append("PsPicoMX Update{");
			for (int i = 0, j = 0; i < newValues.Length; i += 3, ++j)
			{
				int rgb = (newValues[i] << 16) | (newValues[i+1] << 8) | newValues[i+2];
				if (rgb == lastOutputValuesSent[j])
					s.Append($" {rgb:X6}");
				else
					s.Append($" {lastOutputValuesSent[j]:X6}->{rgb:X6}");
			}
			s.Append("}");
			Log.Write(s.ToString());
		}

		// log just the deltas in an MX value update, for debugging
		void LogMXDeltas(byte[] newValues)
		{
			int[] deltas = new int[newValues.Length];
			int nDeltas = 0;
			for (int iNew = 0, iOld = 0; iNew < newValues.Length && iOld < lastOutputValuesSent.Length; iNew += 3, ++iOld)
			{
				int rgbNew = (newValues[iNew] << 16) | (newValues[iNew + 1] << 8) | (newValues[iNew + 2]);
				if (rgbNew != lastOutputValuesSent[iOld])
					deltas[nDeltas++] = iOld;
			}

			if (nDeltas != 0)
			{
				StringBuilder s = new StringBuilder(nDeltas * 10);
				string sep = "";
				for (int i = 0; i < nDeltas; ++i)
				{
					int j = deltas[i];
					int rgbNew = (newValues[j * 3] << 16) | (newValues[j * 3 + 1] << 8) | (newValues[j * 3 + 2]);
					s.Append($"{sep}[{j}] {lastOutputValuesSent[j]:X6}->{rgbNew:X6}");
					sep = ", ";
				}
				Log.Write($"MX Update: {s}");
			}
		}

		// log an MX update message for debugging
		void LogMXMessage(byte[] data, int len)
		{
			StringBuilder s = new StringBuilder(300);
			s.Append("PsPicoMx SET MX{");
			for (int i = 0; i < len; ++i)
				s.Append($" {data[i]:X2}");
			s.Append(" }");
			Log.Write(s.ToString());
		}

		// Last output values sent, in RGB format
		protected int[] lastOutputValuesSent = null;

		protected override bool VerifySettings()
		{
			return true;
		}

		// Arrangement mappings from Pinscape IDs.  These are in the order
		// defined in the Pinscape Feedback Controller protocol, which
		// need not match the order of the DOF enum.  The protocol defines
		// its own ID coding explicitly to insulate against changes to
		// the DOF enum.
		private static readonly LedStripArrangementEnum[] idToArrangement = new[]
		{
			LedStripArrangementEnum.LeftRightTopDown,             // 0 = invalid/undefined -> use default
			LedStripArrangementEnum.LeftRightTopDown,             // 1
			LedStripArrangementEnum.LeftRightBottomUp,            // 2
			LedStripArrangementEnum.RightLeftTopDown,             // 3
			LedStripArrangementEnum.RightLeftBottomUp,            // 4
			LedStripArrangementEnum.TopDownLeftRight,             // 5
			LedStripArrangementEnum.TopDownRightLeft,             // 6
			LedStripArrangementEnum.BottomUpLeftRight,            // 7
			LedStripArrangementEnum.BottomUpRightLeft,            // 8
			LedStripArrangementEnum.LeftRightAlternateTopDown,    // 9
			LedStripArrangementEnum.LeftRightAlternateBottomUp,   // 10
			LedStripArrangementEnum.RightLeftAlternateTopDown,    // 11
			LedStripArrangementEnum.RightLeftAlternateBottomUp,   // 12
			LedStripArrangementEnum.TopDownAlternateLeftRight,    // 13
			LedStripArrangementEnum.TopDownAlternateRightLeft,    // 14
			LedStripArrangementEnum.BottomUpAlternateLeftRight,   // 15
			LedStripArrangementEnum.BottomUpAlternateRightLeft,   // 16
		};

		// Fading curve mappings from Pinscape IDs.  These are in the order
		// defined in the Pinscape Feedback Controller protocol, which need
		// not match the order of the DOF enum.  The protocol defines its
		// own ID coding explicitly to insulate against changes to the DOF
		// enum.
		private static readonly Curve.CurveTypeEnum[] idToCurve = new[]
		{
			Curve.CurveTypeEnum.Linear,                 // 0 = invalid/undefined -> use default
			Curve.CurveTypeEnum.Linear,                 // 1
			Curve.CurveTypeEnum.Linear0To224,           // 2
			Curve.CurveTypeEnum.Linear0To192,           // 3
			Curve.CurveTypeEnum.Linear0To160,           // 4
			Curve.CurveTypeEnum.Linear0To128,           // 5
			Curve.CurveTypeEnum.Linear0To96,            // 6
			Curve.CurveTypeEnum.Linear0To64,            // 7
			Curve.CurveTypeEnum.Linear0To32,            // 8
			Curve.CurveTypeEnum.Linear0To16,            // 9
			Curve.CurveTypeEnum.InvertedLinear,         // 10
			Curve.CurveTypeEnum.SwissLizardsLedCurve,   // 11
		};

		/// <summary>
		/// Automatically update the cabinet configuration from the on-device LED strip
		/// configuration data.
		/// </summary>
		/// <param name="cab"></param>
		public bool UpdateCabinetFromConfig(Cabinet cabinet, PinscapePico.Device device, LedWizEquivalent lweMain, LedWizEquivalent lweWS2811)
		{
			// there's nothing to do if we don't have an underlying Pinscape device
			if (device == null)
			{
				Log.Write($"PinscapePicoMX {Name} auto-config failed: underlying PinscapePico USB device object is null");
				return false;
			}

			// Create a clone of the device
			Device = device;

			// query MX configuration elements, which correspond to LED strips
			int nextLedNumber = 1;
			int numPortsAdded = 0;
			int numOutputsAdded = 0;
			for (byte index = 0; index < 255; ++index)
			{
				// Send an MX CONFIG request, command 0x03, data <Index:BYTE>
				//
				// Reply format:
				//
				//   [0]    = HID Report ID
				//   [1]    = report type code 0x03
				//   [2]    = config index - must match the index we queried
				//   [3]    = flags
				//            0x80 - LedWizEquiv grouping: 0 -> main Pinscape LWE, 1 -> virtual WS2811 LWE
				//            0x07 - color format mask (1=RGB, 2=RBG, 3=GRB, 4=GBR, 5=BRG, 6=BGR)
				//   [4]    = DOF port number, starting at 1; 0 indicates there are no more reports
				//   [5:6]  = UINT16 width of matrix
				//   [7:8]  = UINT16 height of matrix
				//   [9]    = arrangement ID
				//   [10]   = device-side refresh cycle time in milliseconds
				//   [11]   = brightness adjustment factor, 0..100
				//   [12]   = fading curve ID
				//
				byte[] reply = null;
				if (Device.DeviceQuery("QUERY MX", 0x03, new byte[] { index },
					out reply, buf => buf[1] == 0x03 && buf[2] == index, 100))
				{
					// get the flags
					byte flags = reply[3];
					bool useWS2811Lwe = ((flags & 0x80) != 0);
					int colorFormatCode = (flags & 0x07);

					// translate the color code to the DOF enum
					var colorFormat = RGBOrderEnum.RGB;
					switch (colorFormatCode)
					{
						case 1: colorFormat = RGBOrderEnum.RGB; break;
						case 2: colorFormat = RGBOrderEnum.RBG; break;
						case 3: colorFormat = RGBOrderEnum.GRB; break;
						case 4: colorFormat = RGBOrderEnum.GBR; break;
						case 5: colorFormat = RGBOrderEnum.BRG; break;
						case 6: colorFormat = RGBOrderEnum.BGR; break;
					}

					// check the DOF port for EOF
					int dofPort = reply[4];
					if (dofPort == 0)
					{
						// if we didn't scan any items, mention that there's no MX configuration
						if (index == 0)
							Log.Write($"PinscapePicoMX {Name} auto-config: no valid MX LED layouts were found on the device");

						// no more reports - stop scanning
						break;
					}

					// decode it
					int width = Device.ParseReportU16(reply, 5);
					int height = Device.ParseReportU16(reply, 7);
					byte arrangementID = reply[9];
					byte refreshTime = reply[10];
					byte brightness = reply[11];
					byte fadingCurveID = reply[12];

					// Use the shortest refresh time of the ports
					if (index == 0 || refreshTime < deviceRefreshCycleTimeMs)
						deviceRefreshCycleTimeMs = refreshTime;

					// look up the arrangement ID
					var arrangement = (arrangementID < idToArrangement.Length) ?
						idToArrangement[arrangementID] : LedStripArrangementEnum.LeftRightTopDown;

					// Look up the fading curve.  If it matches the protocol ID
					// for one of the DOF pre-defined curves, map it to a pre-defined
					// curve.  If it's in the reserved range for user-defined curves,
					// ask the device for more information on the custom curve.
					String fadingCurveName = "Linear";
					if (fadingCurveID < idToCurve.Length)
					{
						// pre-defined curve
						fadingCurveName = idToCurve[fadingCurveID].ToString();
					}
					else if (fadingCurveID >= 128 && fadingCurveID < 255)
					{
						// First, look up the curve by number to see if we've
						// already create it.  When we create a curve from data
						// stored on the device, we give it a synthesized name
						// based on the curve number from the protocol.
						string localName = $"PinscapePicoMX_{Number}_{fadingCurveID}";
						if (cabinet.Curves.Contains(localName))
						{
							// got it - use the existing entry
							fadingCurveName = localName;
						}
						else
						{
							// query the fading curve
							byte[] fBuf = null;
							if (Device.DeviceQuery("QUERY MX FADING CURVE", 0x04, new byte[] {fadingCurveID}, out fBuf,
									buf => buf[1] == 0x04 && buf[2] == fadingCurveID, 100))
							{
								// Sequence 0: Name reference  }  Only one or the other
								// Sequence 1-5: Custom data   }    of these will be sent
								byte seq = fBuf[3];
								if (seq == 0)
								{
									// pull out the name
									localName = Encoding.GetEncoding(1252).GetString(fBuf, 4, 60).TrimEnd('\0');

									// look it up
									if (cabinet.Curves.Contains(localName))
									{
										// got it - use the local name
										fadingCurveName = localName;
									}
									else
									{
										Log.Write($"PinscapePicoMX ({Device.unitName}) auto-config: index {index}, "
											+ $"referenced fading curve name \"{localName}\" not matched; check your cabinet config XML file");
									}
								}
								else if (seq >= 1 && seq <= 5)
								{
									// custom data - save this section
									int completed = 1 << (seq - 1);
									byte[] data = new byte[256];
									Array.Copy(fBuf, 4, data, (seq - 1) * 60, seq == 5 ? 16 : 60);

									// read the remaining sections
									const int timeout_ms = 100;
									var endTime = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * timeout_ms / 1000);
									while (completed != 0x1F)
									{
										// check for timeout
										var now = Stopwatch.GetTimestamp();
										if (now > endTime)
											break;

										// read another packet
										var dBuf = Device.ReadUSB((uint)TimeSpan.FromTicks(endTime - now).TotalMilliseconds);
										if (dBuf != null && dBuf[1] == 0x04 && dBuf[2] == fadingCurveID && dBuf[3] >= 1 && dBuf[3] <= 5)
										{
											seq = dBuf[3];
											completed |= 1 << (seq - 1);
											Array.Copy(dBuf, 4, data, (seq - 1) * 60, seq == 5 ? 16 : 60);
										}
									}
									
									// if we read all sections, create the custom curve
									if (completed == 0x1F)
									{
										var curve = new Curve();
										curve.Data = data;
										curve.Name = localName;
										cabinet.Curves.Add(curve);
										Log.Write($"Pinscape Pico ({Device.unitName}) auto-config: added user-defined curve with custom data as {localName}");
									}
									else
									{
										Log.Write($"Pinscape Pico ({Device.unitName}) auto-config: failed querying user-defined curve custom data for {localName}");
									}
								}
							}
							else
							{
								Log.Write($"Pinscape Pico ({Device.unitName}) QUERY MX FADING CURVE failed at index {index}, curve ID {fadingCurveID}");
							}
						}
					}

					// create the LED strip object
					var ledStrip = new LedStrip()
					{
						Brightness = brightness,
						ColorOrder = colorFormat,
						FirstLedNumber = nextLedNumber,
						Height = height,
						Width = width,
						LedStripArrangement = arrangement,
						FadingCurveName = fadingCurveName,
						Name = $"PinscapePicoMX_{Number}_{index + 1}",
						OutputControllerName = Name,
					};

					// add it to the cabinet toy list
					cabinet.Toys.Add(ledStrip);

					// Select the LedWizEquivalent to bind the output to
					LedWizEquivalent lwe = lweMain;
					if (useWS2811Lwe)
					{
						lwe = lweWS2811;
						if (lwe == null)
							Log.Write($"Pinscape Pico ({Device.unitName}): port is configured as WS2811 device port, but WS2811 virtual device is not configured");
					}

					// Add the LedWiz Equivalent Output Port to the main Pinscape Pico LWE.
					// Note that we add this to the MAIN PinscapePico unit's LWE, so that
					// the port is associated with the main Pico device in the DOF Config
					// Tool and DOF .ini files.  The main Pico already has an ordinary
					// scalar LedWizEquivalentOutput registered for the same port, since
					// it automatically creates an LWEO for each of its configured output
					// ports, but the DOF Configurator mechanism looks up the LWEO by type
					// (Scalar vs LED Strip) when mapping the .ini files, so it's fine to
					// have multiple LWEO ports registered under the same port number for
					// a given LWE.   This simplifies things for the user by keeping the
					// entire configuration together in a single DOF Config Tool device.
					// We still need this separate MX Controller object for the LED strips,
					// since we need separate UpdateOutputs() implementations for scalar
					// outputs (which the main PinscapePico Controller object handles)
					// and LED Strip outputs (which we handle here).
					var lweo = new LedWizEquivalentOutput() { OutputName = ledStrip.Name, LedWizEquivalentOutputNumber = dofPort };
					if (lwe != null)
					{
						// Remove any prior output at the same port number.  The main
						// Pinscape Pico device auto-configures a scalar port at each
						// port number, which will conflict with the new MX port.
						lwe.Outputs.RemoveAll(Output => Output.LedWizEquivalentOutputNumber == dofPort);

						// add the output
						lwe.Outputs.Add(lweo);
					}

					// add a grid entry
					mxPorts.Add(new MXPort()
					{
						configIndex = index,
						dofPort = dofPort,
						firstOutputIndex = numOutputsAdded,
						height = height,
						width = width,
					});

					// count the port and LED outputs
					numPortsAdded += 1;
					int numLedsCur = width * height;
					int numOutputsCur = numLedsCur * 3;
					numOutputsAdded += numOutputsCur;
					nextLedNumber += numLedsCur;
					Log.Write($"Pinscape PicoMX auto-config: added MX port at output {dofPort}, {width}x{height} grid, "
						+ $"({width * height} LEDs, {arrangement}), serial byte format {colorFormat}, brightness {brightness}%, "
						+ $"LWE {lwe.Name}, LWEO {lweo.OutputName}");
				}
				else
				{
					// Query failed.  Log an error and stop scanning.  It's
					// possible that the failure was transient, but it's more
					// likely that it's something more systematic that makes
					// it pointless to continue scanning:  a USB connection
					// problem, or the Pico is running older firmware that
					// doesn't support the MX features.
					Log.Write($"Pinscape Pico ({Device.unitName}) QUERY MX failed at index {index}");
					break;
				}
			}

			// set the total number of outputs we configured
			numOutputs = numOutputsAdded;

			// Create the last-values-sent array, with one entry per RGB triplet,
			// and populate it initially with invalid RGB values, to force a
			// full refresh to the device on the first update cycle.
			lastOutputValuesSent = new int[numOutputs / 3];
			lastOutputValuesSent.Fill(-1);

			// Construct a list of the individual LED outputs
			ledPorts = new LedPort[numOutputsAdded / 3];
			int i = 0;
			foreach (var mx in mxPorts)
			{
				// add the LEDs for this port, using the USB SET MX LEDS
				// message numbering for the LEDs, which starts at 1
				for (int l = 1; l <= mx.height * mx.width; ++l)
				{
					ledPorts[i++] = new LedPort()
					{
						configIndex = mx.configIndex,
						ledNum = l,
					};
				}
			}

			// summarize it for the log
			if (numOutputsAdded != 0)
			{
				Log.Write($"PinscapePicoMX auto-config: added {numPortsAdded} MX ports with {numOutputsAdded / 3}"
					+ $" LEDS total ({numOutputsAdded} total channels)");
			}

			// indicate success if we configured any outputs
			return numOutputsAdded != 0;
		}

		// The underlying Pinscape Pico device
		[XmlIgnore]
		public PinscapePico.Device Device
		{
			get { return _Device; }
			set { _Device = value; }
		}
		PinscapePico.Device _Device = null;
	}
}
