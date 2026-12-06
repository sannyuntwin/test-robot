' Review and build in a dedicated RC+ test project before use.
' Read-only telemetry; no motion, motors, or I/O writes.
Global Preserve String g_StudioPose$
Global Preserve String g_StudioLive$
Global Preserve Integer g_StudioTest
Global Long g_StudioSequence

Function StudioTest
    g_StudioTest = 12345
Fend

Function StudioReadPose
    Point p
    p = Here
    g_StudioPose$ = Str$(CX(p)) + "," + Str$(CY(p)) + "," + Str$(CZ(p))
    g_StudioPose$ = g_StudioPose$ + "," + Str$(CU(p)) + "," + Str$(CV(p)) + "," + Str$(CW(p))
    g_StudioPose$ = g_StudioPose$ + "," + Str$(Agl(1)) + "," + Str$(Agl(2)) + "," + Str$(Agl(3))
    g_StudioPose$ = g_StudioPose$ + "," + Str$(Agl(4)) + "," + Str$(Agl(5)) + "," + Str$(Agl(6))
Fend

Function StudioTelemetry
    g_StudioLive$ = ""
    g_StudioSequence = 0
    Do
        Call StudioReadPose
        g_StudioSequence = g_StudioSequence + 1
        g_StudioLive$ = Str$(g_StudioSequence) + "," + g_StudioPose$
        Wait 0.2
    Loop
Fend
