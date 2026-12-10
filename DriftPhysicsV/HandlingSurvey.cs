using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Writes every vanilla vehicle model's class, size, and handling values, in handling.meta units, to a CSV file:
    /// the data the NFSU2 rules for vanilla cars are derived from.
    /// </summary>
    static class HandlingSurvey
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Writes the survey; returns its path and the number of models written. Loads each model, so it takes a while.</summary>
        public static string Write(string dumpDir, out int count)
        {
            Directory.CreateDirectory(dumpDir);
            string path = Path.Combine(dumpDir, "vanilla-survey-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv");
            HandlingFields.Field[] fields = HandlingFields.All.Values.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray();

            var header = new List<string> { "model", "handling", "class", "length", "width", "height" };
            foreach (HandlingFields.Field f in fields)
            {
                if (f.Kind == HandlingFields.Kind.Vector)
                {
                    header.Add(f.Name + ".x");
                    header.Add(f.Name + ".y");
                    header.Add(f.Name + ".z");
                }
                else
                {
                    header.Add(f.Name);
                }
            }

            count = 0;
            var seen = new HashSet<int>();
            using (var w = new StreamWriter(path))
            {
                w.WriteLine(string.Join(",", header));
                foreach (VehicleHash hash in Enum.GetValues(typeof(VehicleHash)))
                {
                    if (!seen.Add((int)hash))
                    {
                        continue;
                    }
                    var model = new Model((int)hash);
                    HandlingData h;
                    try
                    {
                        if (!model.IsInCdImage || !model.IsVehicle)
                        {
                            continue;
                        }
                        h = HandlingData.GetByVehicleModel(model);
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (h == null || !h.IsValid)
                    {
                        continue;
                    }

                    int cls = Function.Call<int>(Hash.GET_VEHICLE_CLASS_FROM_NAME, (int)hash);
                    // Dimensions need the model loaded; Request yields to the game while it loads.
                    bool requested = !model.IsLoaded;
                    if (requested)
                    {
                        model.Request(1000);
                    }
                    (Vector3 min, Vector3 max) = model.Dimensions;
                    if (requested)
                    {
                        model.MarkAsNoLongerNeeded();
                    }
                    var bytes = new byte[HandlingFields.BlockSize];
                    Marshal.Copy(h.MemoryAddress, bytes, 0, bytes.Length);
                    var block = new HandlingFields.Block(bytes);

                    var row = new List<string>
                    {
                        hash.ToString().ToUpperInvariant(), HandlingInfo.Name(h), ((VehicleClass)cls).ToString(),
                        F(max.Y - min.Y), F(max.X - min.X), F(max.Z - min.Z),
                    };
                    foreach (HandlingFields.Field f in fields)
                    {
                        object v = f.Read(block);
                        switch (f.Kind)
                        {
                            case HandlingFields.Kind.Vector:
                                var x = (Vector3)v;
                                row.Add(F(x.X));
                                row.Add(F(x.Y));
                                row.Add(F(x.Z));
                                break;
                            case HandlingFields.Kind.Hex:
                                row.Add(((int)v).ToString("X", CultureInfo.InvariantCulture));
                                break;
                            case HandlingFields.Kind.Int:
                                row.Add(((int)v).ToString(Inv));
                                break;
                            default:
                                row.Add(F((float)v));
                                break;
                        }
                    }
                    w.WriteLine(string.Join(",", row));
                    count++;
                }
            }
            return path;
        }

        static string F(float x) => x.ToString("G6", Inv);
    }
}
