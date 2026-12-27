namespace Morion.Document.Graphics;

/// <summary>
/// 表示光柵化畫布或像素緩衝區上之整數矩形邊界（純託管、零相依）。
/// </summary>
/// <param name="X">左上角 X 座標（像素）。</param>
/// <param name="Y">左上角 Y 座標（像素）。</param>
/// <param name="Width">矩形寬度（像素）。</param>
/// <param name="Height">矩形高度（像素）。</param>
public readonly record struct PdfPixelRect(int X, int Y, int Width, int Height)
{
    /// <summary>取得位於原點且尺寸為零的空矩形。</summary>
    public static PdfPixelRect Empty => new(0, 0, 0, 0);

    /// <summary>取得此矩形是否為空（寬度或高度小於等於 0）。</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;
}
