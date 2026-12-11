using Wren.Emu;
using Xunit;

namespace Wren.Script.Tests;

public class SessionTests
{
    private const string Source =
        "DIM a, b\n" +                  // 1
        "ON START\n" +                  // 2
        " a = 1\n" +                    // 3
        " Add 5\n" +                    // 4
        " b = a\n" +                    // 5
        "END ON\n" +                    // 6
        "SUB Add(n)\n" +                // 7
        " DIM t\n" +                    // 8
        " t = n * 2\n" +                // 9
        " a = a + t\n" +                // 10
        "END SUB\n";                    // 11

    [Fact]
    public void StepsStatementByStatementIntoSubs()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        Assert.True(s.Upload(Source).Success);
        var lines = new List<int>();
        for (int i = 0; i < 7; i++)
        {
            Assert.Equal(SessionStop.Statement, s.Step(0.5));
            lines.Add(s.CurrentLine);
        }
        Assert.Equal(new[] { 3, 4, 9, 10, 11, 5, 6 }, lines);     // END SUB and END ON are stops too
        Assert.Equal(SessionStop.TimeUp, s.Step(0.05)); // nothing more to run: waiting for events
    }

    [Fact]
    public void BreakpointShowsLocals()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        s.Upload(Source);
        s.Breakpoints.Add(10);
        s.UpdateBreakpoints();
        Assert.Equal(SessionStop.Breakpoint, s.Run(1));
        Assert.Equal(10, s.CurrentLine);
        Assert.Equal("SUB Add".Split(' ')[1], s.CurrentRoutine!.Name);
        var locals = s.Locals().ToDictionary(v => v.Name, v => v.Value);
        Assert.Equal("5", locals["n"]);
        Assert.Equal("10  ($000A)", locals["t"]);
        Assert.Equal("1", s.Globals().Single(v => v.Name == "a").Value);
        Assert.Equal(SessionStop.TimeUp, s.Run(0.1));
        Assert.Equal("11  ($000B)", s.Globals().Single(v => v.Name == "b").Value);
    }

    [Fact]
    public void StepOverRunsASubWithoutStopping()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        s.Upload(Source);
        Assert.Equal(SessionStop.Statement, s.Step(0.5));
        var lines = new List<int> { s.CurrentLine };
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(SessionStop.Statement, s.StepOver(0.5, s.CallDepth));
            lines.Add(s.CurrentLine);
        }
        Assert.Equal(new[] { 3, 4, 5 }, lines);
        Assert.Equal("11  ($000B)", s.Globals().Single(v => v.Name == "a").Value);
    }

    [Fact]
    public void StepOverStopsAtABreakpointInsideTheSub()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        s.Upload(Source);
        s.Breakpoints.Add(10);
        s.UpdateBreakpoints();
        s.Step(0.5);                                    // line 3
        s.StepOver(0.5, s.CallDepth);                   // line 4
        Assert.Equal(SessionStop.Statement, s.StepOver(0.5, s.CallDepth));
        Assert.Equal(10, s.CurrentLine);
    }

    [Fact]
    public void StepOutReturnsToTheCaller()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        s.Upload(Source);
        for (int i = 0; i < 3; i++) s.Step(0.5);       // 3, 4, 9
        Assert.Equal(9, s.CurrentLine);
        Assert.Equal(SessionStop.Statement, s.StepOut(0.5, s.CallDepth));
        Assert.Equal(5, s.CurrentLine);
    }

    [Fact]
    public void SteppingOverOrOutOfTheEndOfAHandlerRunsOn()
    {
        const string events = "DIM n\nON CHANGE\n n = n + 1\n n = n + 1\nEND ON\n";
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        s.Upload(events);
        Assert.Equal(SessionStop.Statement, s.Step(0.5));           // 3, in the CHANGE at start
        Assert.Equal(SessionStop.Statement, s.StepOver(0.5, s.CallDepth));
        Assert.Equal(4, s.CurrentLine);
        Assert.Equal(SessionStop.Statement, s.StepOver(0.5, s.CallDepth));
        Assert.Equal(5, s.CurrentLine);                             // END ON
        Assert.Equal(SessionStop.HandlerEnded, s.StepOver(0.5, s.CallDepth));
        Assert.Equal(SessionStop.TimeUp, s.Run(0.01));              // the caller runs on
        s.SetInputs(0x0F);                                    // the next CHANGE: no stop
        Assert.Equal(SessionStop.TimeUp, s.Run(0.05));
        Assert.Equal("4", s.Globals().Single().Value);

        var t = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        t.Upload(events);
        t.Step(0.5);
        Assert.Equal(SessionStop.HandlerEnded, t.StepOut(0.5, t.CallDepth));
    }

    [Fact]
    public void RunToCursorStopsAtTheLine()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        s.Upload(Source);
        Assert.True(s.HasStatement(10));
        Assert.True(s.HasStatement(6));                             // END ON
        Assert.False(s.HasStatement(8));                            // a DIM
        Assert.Equal(SessionStop.Statement, s.RunTo(0.5, 10));
        Assert.Equal(10, s.CurrentLine);
    }

    private const string Loops =
        "DIM i, j, n\n" +                     // 1
        "ON START\n" +                        // 2
        " FOR i = 1 TO 3\n" +                 // 3
        "  n = n + i\n" +                     // 4
        " NEXT\n" +                           // 5
        " WHILE j < 2\n" +                    // 6
        "  j = j + 1\n" +                     // 7
        " WEND\n" +                           // 8
        " FOR i = 3 TO 1 STEP -1\n" +         // 9
        "  IF i = 2 THEN EXIT FOR\n" +        // 10
        "  n = n + 1\n" +                     // 11
        " NEXT\n" +                           // 12
        " WHILE n > 0\n" +                    // 13
        "  n = n - 4\n" +                     // 14
        "  IF n < 3 THEN EXIT WHILE\n" +      // 15
        " WEND\n" +                           // 16
        "END ON\n";                           // 17

    /// <summary>
    /// Loops test at the bottom (docs/Bytecode.md, Code shape), yet stop as when they tested
    /// at the top: a FOR line once, as the loop starts; a WHILE line before every test; the
    /// body's lines every pass.
    /// </summary>
    [Fact]
    public void LoopsStopAsTheyAlwaysHave()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        s.Upload(Loops);
        var lines = new List<int>();
        while (s.Step(0.5) == SessionStop.Statement) lines.Add(s.CurrentLine);
        Assert.Equal(new[] { 3, 4, 4, 4, 6, 7, 6, 7, 6, 9, 10, 11, 10, 10, 13, 14, 15, 13, 14, 15, 15, 17 }, lines);

        foreach (var (line, stops) in new[] { (3, 1), (4, 3), (6, 3), (9, 1), (13, 2), (14, 2) })
        {
            var t = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
            t.Upload(Loops);
            t.Breakpoints.Add(line);
            t.UpdateBreakpoints();
            int seen = 0;
            while (t.Run(0.5) == SessionStop.Breakpoint)
            {
                Assert.Equal(line, t.CurrentLine);
                seen++;
            }
            Assert.True(stops == seen, $"line {line}: {seen} stops, expected {stops}");
        }

        var r = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        r.Upload(Loops);
        Assert.Equal(SessionStop.Statement, r.RunTo(0.5, 6));
        Assert.Equal("0", r.Globals().Single(v => v.Name == "j").Value);
        Assert.Equal(SessionStop.Statement, r.StepOver(0.5, r.CallDepth));
        Assert.Equal(7, r.CurrentLine);
        Assert.Equal(SessionStop.Statement, r.StepOver(0.5, r.CallDepth));
        Assert.Equal(6, r.CurrentLine);
    }

    [Fact]
    public void RunFreeIgnoresBreakpoints()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        s.Upload(Source);
        s.Breakpoints.Add(10);
        s.UpdateBreakpoints();
        Assert.Equal(SessionStop.TimeUp, s.RunFree(0.2));
        Assert.Equal("11  ($000B)", s.Globals().Single(v => v.Name == "b").Value);
    }

    [Fact]
    public void LoadingTheSameProgramAgainDoesNotUploadIt()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        var program = Compiler.Compile(Source);
        s.Load(program);
        s.Load(Compiler.Compile(Source));
        Assert.Equal(1, StoreLayout.Version3.WriteCounts(s.ReadFat()).Sum());
        s.Load(Compiler.Compile(Source + "' changed\n"));
        Assert.Equal(1, StoreLayout.Version3.WriteCounts(s.ReadFat()).Sum()); // a comment changes no bytes
        s.Load(Compiler.Compile(Source.Replace("a = 1", "a = 2")));
        Assert.Equal(2, StoreLayout.Version3.WriteCounts(s.ReadFat()).Sum());
    }

    [Fact]
    public void UploadsKeepTheWriteCounts()
    {
        var s = new ThingSession(Run.Kernel, DeviceInfo.Stm8s003f3);
        for (int i = 0; i < 5; i++) s.Upload(Source.Replace("a = 1", $"a = {i + 1}"));
        var counts = StoreLayout.Version3.WriteCounts(s.ReadFat());
        Assert.Equal(5, counts.Sum());
        Assert.Equal(1, counts.Max());
    }
}
