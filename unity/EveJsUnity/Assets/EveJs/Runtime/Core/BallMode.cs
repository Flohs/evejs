namespace EveJs.Movement
{
    /// <summary>
    /// Destiny ball movement modes, ported from server/src/space/destiny.js BALL_MODE.
    /// (RIGID is omitted — static scenery is simply not simulated.)
    /// </summary>
    public enum BallMode : byte
    {
        Stop = 0,
        Goto = 1,
        Follow = 2,
        Orbit = 3,
        Warp = 4,
    }

    /// <summary>
    /// What kind of object an entity is. Drives warp stop distances
    /// (see WarpMath.GetWarpStopDistanceForTarget) and sensible defaults.
    /// Ported from the string `entity.kind` values in server/src/space/runtime.js.
    /// </summary>
    public enum EntityKind : byte
    {
        Ship = 0,
        Drone = 1,
        Fighter = 2,
        Missile = 3,
        Wreck = 4,
        Container = 5,
        Station = 6,
        Stargate = 7,
        Planet = 8,
        Moon = 9,
        Sun = 10,
        AsteroidBelt = 11,
        Other = 12,
    }
}
