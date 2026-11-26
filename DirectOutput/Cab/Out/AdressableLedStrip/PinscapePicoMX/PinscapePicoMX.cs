using DirectOutput.Cab.Out.PSPico;
using DirectOutput.Cab.Toys.Hardware;
using DirectOutput.Cab.Toys.Layer;
using DirectOutput.Cab.Toys.LWEquivalent;
using DirectOutput.FX;
using DirectOutput.General;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Remoting.Messaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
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
			// TO DO - turn off all ports
		}

		protected override int GetNumberOfConfiguredOutputs()
		{
			return numOutputs;
		}

		// update pacing
		DateTime lastTime = DateTime.MinValue;
		protected readonly int MinDataLineDelayMs = 5;
		protected int LongestDataLineDelayMs = 16;

		// Number of configured outputs.  This is the total number of color
		// channels, 3 per LED, for all of the grids combined.
		int numOutputs = 0;

		// Grid list  This represents one configured grid on the device.
		// Pinscape exposes logical grids, which it maps to physical LED
		// strip ports on the device side.  We just need to address the
		// grid as a contiguous array of (width x height) ports.
		class Grid
		{
			public int configIndex;		// Pinscape configuration index
			public int dofPort;			// DOF port number for the MX effect
			public int firstOutputIndex;	// index in the linear output array of the first output
			public int width;				// number of LEDs in each row
			public int height;				// number of rows
		};
		Grid[] grids = new Grid[0];

		protected override void UpdateOutputs(byte[] OutputValues)
		{
			int delay = (int)(DateTime.Now - lastTime).TotalMilliseconds;
			if (lastTime == DateTime.MinValue || delay >= LongestDataLineDelayMs)
			{
				SendUpdateOutputs(OutputValues);
				lastTime = DateTime.Now;
			}
			else
			{
				Thread.Sleep(LongestDataLineDelayMs - delay);
			}
		}

		protected void SendUpdateOutputs(byte[] OutputValues)
		{
			// TO DO - send output updates to the device
		}

		protected override bool VerifySettings()
		{
			return true;
		}

		// Fading curve mappings from Pinscape IDs.  These are in the order
		// defined in the Pinscape Feedback Controller protocol, which need
		// not match the order of the DOF enum.  (Fixing the order for the
		// protocol protects against future changes to the DOF ordering.)
		private static readonly Curve.CurveTypeEnum[] idToCurve = new[]
		{
			Curve.CurveTypeEnum.Linear,   // invalid entry; map to Linear as a default
			Curve.CurveTypeEnum.Linear,
			Curve.CurveTypeEnum.Linear0To224,
			Curve.CurveTypeEnum.Linear0To192,
			Curve.CurveTypeEnum.Linear0To160,
			Curve.CurveTypeEnum.Linear0To128,
			Curve.CurveTypeEnum.Linear0To96,
			Curve.CurveTypeEnum.Linear0To64,
			Curve.CurveTypeEnum.Linear0To32,
			Curve.CurveTypeEnum.Linear0To16,
			Curve.CurveTypeEnum.InvertedLinear,
			Curve.CurveTypeEnum.SwissLizardsLedCurve,
		};

		/// <summary>
		/// Automatically update the cabinet configuration from the on-device LED strip
		/// configuration data.
		/// </summary>
		/// <param name="cab"></param>
		public void UpdateCabinetFromConfig(Cabinet cabinet)
		{
			// there's nothing to do if we don't have an underlying Pinscape device
			if (Device == null)
			{
				Log.Write($"PinscapePicoMX {Name} auto-config failed: underlying PinscapePico USB device object is null");
				return;
			}

			// ignore if there's no MX unit number defined in the device setup
			if (Device.mxLedWizEquivUnitNum == 0)
			{
				Log.Write($"PinscapePicoMX {Name} auto-config skipped: the device doesn't have an MX configuration (or it has one, but it's invalid)");
				return;
			}

			if (Device.mxLedWizEquivUnitNum < 30 || Device.mxLedWizEquivUnitNum > 39)
			{
				Log.Write($"PinscapePicoMX {Name} auto-config failed: MX unit number {Device.mxLedWizEquivUnitNum} is invalid (must be 30-39)");
				return;
			}

			// ignore if we've already added this device
			if (cabinet.OutputControllers.Contains(Name))
			{
				Log.Write($"PinscapePicoMX auto-config failed: {Name} already exists in the cabinet config; can't add a new one");
				return;
			}

			// ignore if there's already an LedWiz equivalent with our MX unit number
			if (cabinet.Toys.Any(T => T is LedWizEquivalent && ((LedWizEquivalent)T).LedWizNumber == Device.mxLedWizEquivUnitNum))
			{
				Log.Write($"PinscapePicoMX auto-config failed: an MX controller with LedWiz Equivalent Unit Number {Device.mxLedWizEquivUnitNum} "
					+ "already exists in the cabinet config; can't add this Pinscape Pico device as an MX controller");
				return;
			}

			// no LedWiz equivalent created yet
			LedWizEquivalent lwe = null;

			// query MX configuration elements, which correspond to LED strips
			int numOutputsAdded = 0;
			List<Grid> gridsAdded = new List<Grid>();
			byte index = 0;
			for (bool done = false; !done ; ++index)
			{
				if (Device.DeviceRequest("QUERY MX", 0x03, new byte[] { index }))
				{
					// scan for the reply, which might not appear immediately, as
					// others might be pending; we can simply ignore other reports
					for (int i = 0; i < 16; ++i)
					{
						// Look for an MX CONFIG REPORT:
						//
						//   [0]    = HID Report ID
						//   [1]    = report type code 0x03
						//   [2]    = config index - must match the index we queried
						//   [3]    = DOF port number, starting at 1; 0 indicates there are no more reports
						//   [4:5]  = UINT16 height of matrix
						//   [6:7]  = UINT16 width of matrix
						//   [8]    = brightness adjustment factor, 0..100
						//   [9]    = fading curve ID
						//
						var buf = Device.ReadUSB(100);
						if (buf != null && buf[1] == 0x03 && buf[2] == index)
						{
							// this is our report - check the DOF port for EOF
							int dofPort = buf[3];
							if (dofPort == 0)
							{
								// if we didn't scan any items, mention that there's no MX configuration
								if (index == 0)
									Log.Write($"PinscapePicoMX auto-config: {Name} not configured because no valid MX LED layouts were found on the device");

								// no more reports - exit the config scan loop
								done = true;
								break;
							}

							// decode it
							int width = Device.ParseReportU16(buf, 6);
							int height = Device.ParseReportU16(buf, 4);
							int brightness = buf[8];
							int fadingCurveID = buf[9];

							// look up the fading curve
							var fadingCurve = (fadingCurveID < idToCurve.Length) ?
								idToCurve[fadingCurveID] : Curve.CurveTypeEnum.Linear;

							// We have a valid MX entry, so we'll need an LedWiz equivalent
							// for the MX ports.  Create it on the first valid port we find.
							if (lwe == null)
							{
								// add the controller to the active set
								Log.Write($"PinscapePicoMX auto-config: Detected and added controller number {Number} with name {Name}");
								cabinet.OutputControllers.Add(this);

								// create a new LedWiz equivalent
								lwe = new LedWizEquivalent();
								lwe.LedWizNumber = Device.mxLedWizEquivUnitNum;
								lwe.Name = $"{Device.name}#{Device.unitNo} MX Equivalent";

								// add it to the cabinet if it's not already present
								if (!cabinet.Toys.Contains(lwe.Name))
								{
									cabinet.Toys.Add(lwe);
									Log.Write($"Added LedWiz Equivalent number {lwe.LedWizNumber} with name {lwe.Name} for "
										+ $"PinscapePicoMX number {Device.unitNo}");
								}
								else
								{
									Log.Write($"PinscapePico MX auto-config failed: LedWiz equivalent {lwe.Name} already exists "
										+ "in cabinet configuration; new device can't be added, so effects might not work");
									return;
								}
							}

							// create the LED strip object
							var ledStrip = new LedStrip()
							{
								Brightness = brightness,
								ColorOrder = RGBOrderEnum.RGB,     // Pinscape Pico exposes logical ports in RGB order for all device types
								FirstLedNumber = 1,                // each MX port gets its own logical strip, so the first LED is always #1
								Height = height,
								Width = width,
								LedStripArrangement = LedStripArrangementEnum.TopDownLeftRight,   // Pinscape Pico exposes the logical array in fixed order
								FadingCurveName = fadingCurve.ToString(),
								Name = $"PinscapePicoMX_{index + 1}",
								OutputControllerName = Name,
							};

							// add it to the cabinet toy list
							cabinet.Toys.Add(ledStrip);

							// add the LedWiz Equivalent output port
							lwe.Outputs.Add(new LedWizEquivalentOutput() { OutputName = ledStrip.Name, LedWizEquivalentOutputNumber = dofPort });

							// add a grid entry
							gridsAdded.Add(new Grid()
							{
								configIndex = index,
								dofPort = dofPort,
								firstOutputIndex = numOutputsAdded,
								height = height,
								width = width,
							});

							// count the outputs
							numOutputsAdded += width * height * 3;

							// we found the report, so stop scanning incoming reports
							break;
						}
					}
				}
				else 
				{
					// query failed - stop asking
					Log.Write($"Pinscape Pico ({Device.unitName}) QUERY MX failed at index {index}");
					break;
				}
			}

			// set the total number of outputs we configured
			numOutputs = numOutputsAdded;

			Log.Write($"PinscapePicoMX auto-config: added {index} MX ports with {numOutputsAdded / 3} LEDS total ({numOutputsAdded} total channels");
		}

		// The underlying Pinscape Pico device
		public PinscapePico.Device Device
		{
			get { return _Device; }
			set { _Device = value; }
		}
		PinscapePico.Device _Device = null;
	}
}
