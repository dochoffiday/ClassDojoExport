namespace ClassDojoExport.Auth;

public sealed class CachedCookie
{
    public string Name { get; set; } = "";

    public string Value { get; set; } = "";

    public string Domain { get; set; } = "";

    public string Path { get; set; } = "/";

    public double Expires { get; set; } = -1;
}
