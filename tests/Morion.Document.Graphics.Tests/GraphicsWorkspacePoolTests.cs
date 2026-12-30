using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 驗證有界共用光柵化工作區池 <see cref="GraphicsRenderWorkspacePool"/> 之容量上限、精確尺寸重用、異常淘汰與即時回收機制。
/// </summary>
[TestClass]
public sealed class GraphicsWorkspacePoolTests
{
    /// <summary>驗證測試前後皆可透過 <see cref="PdfGraphics.ReleasePooledWorkspaces"/> 歸零保留數量與畫布位元組。</summary>
    [TestInitialize]
    public void Setup() => PdfGraphics.ReleasePooledWorkspaces();

    /// <summary>清理測試保留之工作區。</summary>
    [TestCleanup]
    public void Cleanup() => PdfGraphics.ReleasePooledWorkspaces();

    /// <summary>驗證同尺寸連續租借會重用同一個工作區執行個體，且呼叫回收 API 後保留量歸零。</summary>
    [TestMethod]
    public void Given_SameDimensions_When_RentReturnAndReleaseCalled_Then_ReusesInstanceAndTrimsToZero()
    {
        // Arrange
        GraphicsRenderWorkspace? first;
        GraphicsRenderWorkspace? second;

        // Act
        using (WorkspaceLease lease1 = GraphicsRenderWorkspacePool.RentPdf(64, 48))
        {
            first = lease1.Workspace;
        }

        int retainedAfterFirst = GraphicsRenderWorkspacePool.RetainedPdfCount;
        long bytesAfterFirst = GraphicsRenderWorkspacePool.RetainedPdfCanvasBytes;

        using (WorkspaceLease lease2 = GraphicsRenderWorkspacePool.RentPdf(64, 48))
        {
            second = lease2.Workspace;
        }

        PdfGraphics.ReleasePooledWorkspaces();

        // Assert
        Assert.IsNotNull(first);
        Assert.AreSame(first, second);
        Assert.AreEqual(1, retainedAfterFirst);
        Assert.AreEqual(64L * 48L * 4L, bytesAfterFirst);
        Assert.AreEqual(0, GraphicsRenderWorkspacePool.RetainedPdfCount);
        Assert.AreEqual(0L, GraphicsRenderWorkspacePool.RetainedPdfCanvasBytes);
    }

    /// <summary>驗證標記為損毀（IsFaulted）之工作區於 Dispose 時直接淘汰而不歸還至共用池。</summary>
    [TestMethod]
    public void Given_FaultedWorkspace_When_Disposed_Then_NotReturnedToPool()
    {
        // Arrange
        using (WorkspaceLease lease = GraphicsRenderWorkspacePool.RentPdf(32, 32))
        {
            // Act
            lease.MarkFaulted();
        }

        // Assert
        Assert.AreEqual(0, GraphicsRenderWorkspacePool.RetainedPdfCount);
        Assert.AreEqual(0L, GraphicsRenderWorkspacePool.RetainedPdfCanvasBytes);
    }

    /// <summary>驗證高併發平行租借下 PDF 與 SVG 工作區池保留數量與總位元組皆不超過硬上限。</summary>
    [TestMethod]
    public void Given_ParallelWorkspaceRentals_When_AllCompleted_Then_RetainedCountAndBytesStayWithinBounds()
    {
        // Arrange
        int iterations = Math.Max(24, Environment.ProcessorCount * 3);

        // Act
        Parallel.For(0, iterations, static i =>
        {
            using WorkspaceLease pdfLease = GraphicsRenderWorkspacePool.RentPdf(128, 96);
            using WorkspaceLease svgLease = GraphicsRenderWorkspacePool.RentSvg(64, 64);
            Assert.AreEqual(128, pdfLease.Backend.Width);
            Assert.AreEqual(64, svgLease.Backend.Width);
        });

        int pdfCount = GraphicsRenderWorkspacePool.RetainedPdfCount;
        long pdfBytes = GraphicsRenderWorkspacePool.RetainedPdfCanvasBytes;
        int svgCount = GraphicsRenderWorkspacePool.RetainedSvgCount;
        long svgBytes = GraphicsRenderWorkspacePool.RetainedSvgCanvasBytes;

        // Assert
        Assert.IsTrue(pdfCount > 0 && pdfCount <= GraphicsRenderWorkspacePool.PdfPool.MaxCount);
        Assert.IsTrue(pdfBytes <= GraphicsRenderWorkspacePool.PdfPool.MaxTotalCanvasBytes);
        Assert.IsTrue(svgCount > 0 && svgCount <= GraphicsRenderWorkspacePool.SvgPool.MaxCount);
        Assert.IsTrue(svgBytes <= GraphicsRenderWorkspacePool.SvgPool.MaxTotalCanvasBytes);
    }
}
