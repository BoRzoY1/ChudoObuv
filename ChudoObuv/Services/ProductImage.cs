using System.IO;
using System.Windows.Media.Imaging;

namespace ChudoObuv.Services;

public static class ProductImage
{
    public static BitmapImage Load(string name)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Resources",
                "Images", Path.GetFileName(name));
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine(error.Message);
        }
        return new BitmapImage(new Uri("pack://application:,,,/Resources/picture.png"));
    }
}
