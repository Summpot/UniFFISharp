using UniFfiBench = UniffiBench.UniffiBenchMethods;
using BoltBench = UniffiBench.Bolt.UniffiBenchMethods;
using DiplomatOps = DiplomatBench.BenchOps;
using CsBindgen = CsBindgenBench.CsBindgenNative;
using Interoptopus = InteroptopusBench.Interop;

namespace UniFFISharp.Diplomat.Benchmark;

public static partial class Program
{
    private static void VerifyRecords()
    {
        // Pass Point3D
        var uPoint = new UniffiBench.Point3D(1.0, 2.0, 3.0);
        var bPoint = new UniffiBench.Bolt.Point3D(1.0, 2.0, 3.0);
        var dPoint = new DiplomatBench.Point3D { X = 1.0, Y = 2.0, Z = 3.0 };
        var cPoint = new CsBindgenBench.Point3D { x = 1.0, y = 2.0, z = 3.0 };
        var iPoint = new InteroptopusBench.Point3D { x = 1.0, y = 2.0, z = 3.0 };
        double uDist = UniFfiBench.BenchPassPoint(uPoint);
        double bDist = BoltBench.BenchPassPoint(bPoint);
        double dDist = DiplomatOps.BenchPassPoint(dPoint);
        double cDist = CsBindgen.cs_bench_pass_point(cPoint);
        double iDist = Interoptopus.interop_bench_pass_point(iPoint);
        Require(Math.Abs(uDist - 14) < 1e-6 && Math.Abs(uDist - dDist) < 1e-6 && Math.Abs(uDist - bDist) < 1e-6 && Math.Abs(uDist - cDist) < 1e-6 && Math.Abs(uDist - iDist) < 1e-6, "PassPoint mismatch");
        Console.WriteLine($"[✓] PassPoint: UniFFISharp (UniFFI)={uDist}, UniFFISharp (BoltFFI)={bDist}, Diplomat={dDist}, CsBindgen={cDist}, Interoptopus={iDist}");

        // Roundtrip Point3D
        var uRtPoint = UniFfiBench.BenchRoundtripPoint(uPoint, 10.0, 20.0, 30.0);
        var bRtPoint = BoltBench.BenchRoundtripPoint(bPoint, 10.0, 20.0, 30.0);
        var dRtPoint = DiplomatOps.BenchRoundtripPoint(dPoint, 10.0, 20.0, 30.0);
        var cRtPoint = CsBindgen.cs_bench_roundtrip_point(cPoint, 10.0, 20.0, 30.0);
        var iRtPoint = Interoptopus.interop_bench_roundtrip_point(iPoint, 10.0, 20.0, 30.0);
        Require(uRtPoint.X == 11 && uRtPoint.Y == 22 && uRtPoint.Z == 33, "RoundtripPoint coordinates mismatch");
        Require(uRtPoint.X == dRtPoint.X && uRtPoint.Y == dRtPoint.Y && uRtPoint.Z == dRtPoint.Z, "RoundtripPoint mismatch");
        Require(uRtPoint.X == bRtPoint.X && uRtPoint.Y == bRtPoint.Y && uRtPoint.Z == bRtPoint.Z, "RoundtripPoint BoltFFI mismatch");
        Require(uRtPoint.X == cRtPoint.x && uRtPoint.Y == cRtPoint.y && uRtPoint.Z == cRtPoint.z, "RoundtripPoint csbindgen mismatch");
        Require(uRtPoint.X == iRtPoint.x && uRtPoint.Y == iRtPoint.y && uRtPoint.Z == iRtPoint.z, "RoundtripPoint interoptopus mismatch");
        Console.WriteLine($"[✓] RoundtripPoint: UniFFISharp (UniFFI)=({uRtPoint.X},{uRtPoint.Y},{uRtPoint.Z}), UniFFISharp (BoltFFI)=({bRtPoint.X},{bRtPoint.Y},{bRtPoint.Z}), Diplomat=({dRtPoint.X},{dRtPoint.Y},{dRtPoint.Z}), CsBindgen=({cRtPoint.x},{cRtPoint.y},{cRtPoint.z}), Interoptopus=({iRtPoint.x},{iRtPoint.y},{iRtPoint.z})");

        // Pass UserInfo
        var uUser = new UniffiBench.UserInfo(12345, 25, 98.5, true);
        var bUser = new UniffiBench.Bolt.UserInfo(12345, 25, 98.5, true);
        var dUser = new DiplomatBench.UserInfo { Id = 12345, Age = 25, Score = 98.5, IsActive = true };
        var cUser = new CsBindgenBench.UserInfo { id = 12345, age = 25, score = 98.5, is_active = true };
        var iUser = new InteroptopusBench.UserInfo { id = 12345, age = 25, score = 98.5, is_active = true };
        ulong uUserRes = UniFfiBench.BenchPassUserInfo(uUser);
        ulong bUserRes = BoltBench.BenchPassUserInfo(bUser);
        ulong dUserRes = DiplomatOps.BenchPassUserInfo(dUser);
        ulong cUserRes = CsBindgen.cs_bench_pass_user_info(cUser);
        ulong iUserRes = Interoptopus.interop_bench_pass_user_info(iUser);
        Require(uUserRes == 12468 && uUserRes == dUserRes && uUserRes == bUserRes && uUserRes == cUserRes && uUserRes == iUserRes, "PassUserInfo mismatch");
        Console.WriteLine($"[✓] PassUserInfo: UniFFISharp (UniFFI)={uUserRes}, UniFFISharp (BoltFFI)={bUserRes}, Diplomat={dUserRes}, CsBindgen={cUserRes}, Interoptopus={iUserRes}");
    }
}
