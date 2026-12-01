using System.Xml;
using System.Xml.Linq;

namespace OfflinePhotoManager.Api.Services;

public static class XmpSidecarWriter
{
    private const long MaximumSidecarBytes = 16 * 1024 * 1024;
    private static readonly XNamespace XmpNamespace = "adobe:ns:meta/";
    private static readonly XNamespace RdfNamespace = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace IptcNamespace = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/";

    public static string WritePersonNames(
        string imagePath,
        IReadOnlyCollection<string> personNames)
    {
        var names = personNames
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (names.Length == 0 || names.Any(name =>
                name.Length > 100 || name.Any(char.IsControl)))
        {
            throw new InvalidDataException("There are no valid person names to export.");
        }

        var sidecarPath = Path.ChangeExtension(imagePath, ".xmp");
        var sidecarInfo = new FileInfo(sidecarPath);
        if (sidecarInfo.LinkTarget is not null)
        {
            throw new IOException("The XMP sidecar path is a symbolic link.");
        }

        var document = sidecarInfo.Exists
            ? LoadExisting(sidecarPath, sidecarInfo.Length)
            : CreateDocument();
        var description = GetDescription(document);
        description.SetAttributeValue(XNamespace.Xmlns + "Iptc4xmpExt", IptcNamespace);

        var personInImage = description.Element(IptcNamespace + "PersonInImage");
        XElement bag;
        if (personInImage is null)
        {
            personInImage = new XElement(
                IptcNamespace + "PersonInImage",
                new XElement(RdfNamespace + "Bag"));
            description.Add(personInImage);
            bag = personInImage.Element(RdfNamespace + "Bag")!;
        }
        else
        {
            bag = personInImage.Element(RdfNamespace + "Bag") ??
                  throw new InvalidDataException(
                      "The existing XMP PersonInImage value is not an RDF bag.");
        }

        var existingNames = bag.Elements(RdfNamespace + "li")
            .Select(item => item.Value)
            .ToHashSet(StringComparer.Ordinal);
        var addedNames = names.Where(name => existingNames.Add(name)).ToArray();
        if (addedNames.Length == 0)
        {
            return sidecarPath;
        }

        foreach (var name in addedNames)
        {
            bag.Add(new XElement(RdfNamespace + "li", name));
        }

        var temporaryPath = $"{sidecarPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       16 * 1024,
                       FileOptions.WriteThrough))
            {
                document.Save(stream);
                stream.Flush(flushToDisk: true);
            }

            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    temporaryPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(temporaryPath, sidecarPath, overwrite: true);
            return sidecarPath;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static XDocument LoadExisting(string path, long length)
    {
        if (length > MaximumSidecarBytes)
        {
            throw new InvalidDataException("The existing XMP sidecar exceeds the 16 MB limit.");
        }

        try
        {
            using var reader = XmlReader.Create(
                path,
                new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = MaximumSidecarBytes
                });
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException(
                "The existing XMP sidecar is not valid XML and was left unchanged.",
                exception);
        }
    }

    private static XDocument CreateDocument()
    {
        var description = new XElement(
            RdfNamespace + "Description",
            new XAttribute(RdfNamespace + "about", string.Empty),
            new XAttribute(XNamespace.Xmlns + "Iptc4xmpExt", IptcNamespace));
        return new XDocument(
            new XElement(
                XmpNamespace + "xmpmeta",
                new XAttribute(XNamespace.Xmlns + "x", XmpNamespace),
                new XElement(
                    RdfNamespace + "RDF",
                    new XAttribute(XNamespace.Xmlns + "rdf", RdfNamespace),
                    description)));
    }

    private static XElement GetDescription(XDocument document)
    {
        var description = document.Descendants(RdfNamespace + "Description").FirstOrDefault();
        if (description is not null)
        {
            return description;
        }

        var xmpMeta = document.Root;
        if (xmpMeta is null)
        {
            throw new InvalidDataException("The existing XMP sidecar has no document root.");
        }

        var rdf = document.Descendants(RdfNamespace + "RDF").FirstOrDefault();
        if (rdf is null)
        {
            rdf = new XElement(
                RdfNamespace + "RDF",
                new XAttribute(XNamespace.Xmlns + "rdf", RdfNamespace));
            xmpMeta.Add(rdf);
        }

        description = new XElement(
            RdfNamespace + "Description",
            new XAttribute(RdfNamespace + "about", string.Empty));
        rdf.Add(description);
        return description;
    }
}
