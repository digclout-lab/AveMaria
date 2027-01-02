using RustServerManager.Panel;

public class SteamLogTests
{
    [Fact]
    public void Reads_only_new_complete_lines_and_survives_rotation()
    {
        var path = Path.GetTempFileName();
        try
        {
            long offset = 0;
            Assert.Empty(SteamCmd.ReadNew(path, ref offset));
            File.WriteAllText(path, "one\ntwo\nthr");
            Assert.Equal(["one", "two"], SteamCmd.ReadNew(path, ref offset));
            File.AppendAllText(path, "ee\n");
            Assert.Equal(["three"], SteamCmd.ReadNew(path, ref offset));
            File.WriteAllText(path, "new\n");
            Assert.Equal(["new"], SteamCmd.ReadNew(path, ref offset));
        }
        finally { File.Delete(path); }
    }
}
