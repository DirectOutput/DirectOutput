using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace DirectOutput.Cab.Out.AdressableLedStrip
{
	/// <summary>
	/// PinscapePicoMXAutoConfigurator is a helper for the regular Pinscape Pico auto-configurator
	/// that creates the auxiliary MX controller for a Pinscape Pico unit with LED strips.  This
	/// auto-configurator is only a helper, so it doesn't populate anything during its own
	/// construction; it relies on the regular Pinscape Pico configurator to invoke it.
	/// </summary>
	public class PinscapePicoMXAutoConfigurator : IAutoConfigOutputController
	{
		static PinscapePicoMXAutoConfigurator()
		{
		}

		private static List<PinscapePicoMX> Devices = new List<PinscapePicoMX>();

		private static bool inited = false;

		private static Cabinet cabinet = null;

		public static void AddDevice(PinscapePicoMX dev)
		{
			if (!Devices.Contains(dev))
			{
				dev.Number = (short)(Devices.Count + 1);
				Devices.Add(dev);

				try
				{
					// Auto-configuration device order is unpredictable, so only add this
					// controller to the cabinet if it's not already there.
					if (inited && cabinet != null)
						dev.UpdateCabinetFromConfig(cabinet);
				}
				catch (Exception e)
				{
					Log.Exception(e);
				}
			}
		}

		public static void RemoveAllDevices()
		{
			Devices.Clear();
		}

		/// <summary>
		/// Get the list of discovered devices
		/// </summary>
		public static List<PinscapePicoMX> AllDevices()
		{
			return Devices;
		}

		/// <summary>
		/// Detect and configure Pinscape Pico devices with LED strips
		/// </summary>
		/// <param name="Cabinet">The cabinet object to which the automatically detected IOutputController objects are added if necessary.</param>
		public void AutoConfig(Cabinet Cabinet)
		{
			cabinet = Cabinet;
			List<int> Preconfigured = new List<int>(Cabinet.OutputControllers.Where(OC => OC is PinscapePicoMX).Select(C => ((PinscapePicoMX)C).Number));
			foreach (var device in PinscapePicoMXAutoConfigurator.AllDevices())
			{
				if (!Preconfigured.Contains(device.Number))
					device.UpdateCabinetFromConfig(cabinet);
			}
			inited = true;
		}
	}
}
