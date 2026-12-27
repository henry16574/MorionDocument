using System;
using System.IO;
using Morion.Document.Templates;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Opens a Word (<c>.docx</c>, <c>.dotx</c>, or Flat OPC <c>.xml</c>) template from bytes,
    /// applies Mustache-style declarative data bindings (<c>{{Key}}</c>, <c>{{#Items}}</c>, <c>{{^Empty}}</c>,
    /// <c>{{image:Logo}}</c>), and returns the bound <c>.docx</c> package bytes.
    /// </summary>
    /// <param name="templateBytes">Raw bytes of the source Word template.</param>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>The bound Word document bytes.</returns>
    public static byte[] BindWordTemplate(
        byte[] templateBytes,
        TemplateDataModel data,
        TemplateBindOptions? options = null) =>
        WordTemplateEditor.Open(templateBytes).BindData(data, options).ToBytes();

    /// <summary>
    /// Opens a Word template from bytes, populates a <see cref="TemplateDataModel"/> inline,
    /// and returns the bound <c>.docx</c> package bytes.
    /// </summary>
    /// <param name="templateBytes">Raw bytes of the source Word template.</param>
    /// <param name="configureData">Fluent callback populating binding values.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>The bound Word document bytes.</returns>
    public static byte[] BindWordTemplate(
        byte[] templateBytes,
        Action<TemplateDataModel> configureData,
        TemplateBindOptions? options = null) =>
        WordTemplateEditor.Open(templateBytes).BindData(configureData, options).ToBytes();

    /// <summary>
    /// Opens a Word template from disk, applies declarative data bindings, and returns the bound bytes.
    /// </summary>
    /// <param name="templatePath">Path to the source <c>.docx</c>, <c>.dotx</c>, or Flat OPC <c>.xml</c> template.</param>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>The bound Word document bytes.</returns>
    public static byte[] BindWordTemplate(
        string templatePath,
        TemplateDataModel data,
        TemplateBindOptions? options = null) =>
        WordTemplateEditor.Open(templatePath).BindData(data, options).ToBytes();

    /// <summary>
    /// Opens a Word template from disk, applies declarative data bindings, and saves the bound document to <paramref name="outputPath"/>.
    /// </summary>
    /// <param name="templatePath">Path to the source Word template.</param>
    /// <param name="outputPath">Destination file path (<c>.docx</c>, <c>.dotx</c>, or <c>.xml</c>).</param>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    public static void BindWordTemplate(
        string templatePath,
        string outputPath,
        TemplateDataModel data,
        TemplateBindOptions? options = null) =>
        WordTemplateEditor.Open(templatePath).BindData(data, options).Save(outputPath);

    /// <summary>
    /// Opens a Word template from a stream, applies declarative data bindings, and returns the bound bytes.
    /// </summary>
    /// <param name="templateStream">Readable stream containing the source Word template.</param>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>The bound Word document bytes.</returns>
    public static byte[] BindWordTemplate(
        Stream templateStream,
        TemplateDataModel data,
        TemplateBindOptions? options = null) =>
        WordTemplateEditor.Open(templateStream).BindData(data, options).ToBytes();

    /// <summary>
    /// Opens a PowerPoint (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, or <c>.sldx</c>) template from bytes,
    /// applies Mustache-style declarative data bindings (scalars, conditionals, slide-repeat loops,
    /// table row loops, and image replacements), and returns the bound <c>.pptx</c> bytes.
    /// </summary>
    /// <param name="templateBytes">Raw bytes of the source PowerPoint template.</param>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>The bound presentation bytes.</returns>
    public static byte[] BindPresentationTemplate(
        byte[] templateBytes,
        TemplateDataModel data,
        TemplateBindOptions? options = null) =>
        PresentationTemplateEditor.Open(templateBytes).BindData(data, options).ToBytes();

    /// <summary>
    /// Opens a PowerPoint template from bytes, populates a <see cref="TemplateDataModel"/> inline,
    /// and returns the bound <c>.pptx</c> bytes.
    /// </summary>
    /// <param name="templateBytes">Raw bytes of the source PowerPoint template.</param>
    /// <param name="configureData">Fluent callback populating binding values.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>The bound presentation bytes.</returns>
    public static byte[] BindPresentationTemplate(
        byte[] templateBytes,
        Action<TemplateDataModel> configureData,
        TemplateBindOptions? options = null) =>
        PresentationTemplateEditor.Open(templateBytes).BindData(configureData, options).ToBytes();

    /// <summary>
    /// Opens a PowerPoint template from disk, applies declarative data bindings, and returns the bound bytes.
    /// </summary>
    /// <param name="templatePath">Path to the source presentation template.</param>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>The bound presentation bytes.</returns>
    public static byte[] BindPresentationTemplate(
        string templatePath,
        TemplateDataModel data,
        TemplateBindOptions? options = null) =>
        PresentationTemplateEditor.Open(templatePath).BindData(data, options).ToBytes();

    /// <summary>
    /// Opens a PowerPoint template from disk, applies declarative data bindings, and saves the bound presentation to <paramref name="outputPath"/>.
    /// </summary>
    /// <param name="templatePath">Path to the source presentation template.</param>
    /// <param name="outputPath">Destination file path (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, or <c>.sldx</c>).</param>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    public static void BindPresentationTemplate(
        string templatePath,
        string outputPath,
        TemplateDataModel data,
        TemplateBindOptions? options = null) =>
        PresentationTemplateEditor.Open(templatePath).BindData(data, options).Save(outputPath);

    /// <summary>
    /// Opens a PowerPoint template from a stream, applies declarative data bindings, and returns the bound bytes.
    /// </summary>
    /// <param name="templateStream">Readable stream containing the source presentation template.</param>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>The bound presentation bytes.</returns>
    public static byte[] BindPresentationTemplate(
        Stream templateStream,
        TemplateDataModel data,
        TemplateBindOptions? options = null) =>
        PresentationTemplateEditor.Open(templateStream).BindData(data, options).ToBytes();
}
