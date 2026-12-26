namespace Xygnal.Application.Actions;

public interface IImageProcessor
{
    /// <summary>
    /// Decodes an uploaded JPEG and encodes it again without its metadata. The preview shows and the provider gets
    /// these same bytes. Refuses anything Instagram wouldn't take.
    /// </summary>
    byte[] CleanJpeg(string base64);
}
