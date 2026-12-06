namespace S3Lite
{
    using System;
    using System.Xml;

    /// <summary>
    /// XmlWriter wrapper that always writes full end elements instead of self-closing tags.
    /// </summary>
    internal class XmlWriterExtended : XmlWriter
    {
        private XmlWriter _BaseWriter;

        public XmlWriterExtended(XmlWriter w)
        {
            _BaseWriter = w;
        }

        // Force WriteEndElement to use WriteFullEndElement
        public override void WriteEndElement() { _BaseWriter.WriteFullEndElement(); }

        public override void WriteFullEndElement()
        {
            _BaseWriter.WriteFullEndElement();
        }

        public override void Close()
        {
            _BaseWriter.Close();
        }

        public override void Flush()
        {
            _BaseWriter.Flush();
        }

        public override string? LookupPrefix(string ns)
        {
            return (_BaseWriter.LookupPrefix(ns));
        }

        public override void WriteBase64(byte[] buffer, int index, int count)
        {
            _BaseWriter.WriteBase64(buffer, index, count);
        }

        public override void WriteCData(string? text)
        {
            _BaseWriter.WriteCData(text);
        }

        public override void WriteCharEntity(char ch)
        {
            _BaseWriter.WriteCharEntity(ch);
        }

        public override void WriteChars(char[] buffer, int index, int count)
        {
            _BaseWriter.WriteChars(buffer, index, count);
        }

        public override void WriteComment(string? text)
        {
            _BaseWriter.WriteComment(text);
        }

        public override void WriteDocType(string name, string? pubid, string? sysid, string? subset)
        {
            _BaseWriter.WriteDocType(name, pubid, sysid, subset);
        }

        public override void WriteEndAttribute()
        {
            _BaseWriter.WriteEndAttribute();
        }

        public override void WriteEndDocument()
        {
            _BaseWriter.WriteEndDocument();
        }

        public override void WriteEntityRef(string name)
        {
            _BaseWriter.WriteEntityRef(name);
        }

        public override void WriteProcessingInstruction(string name, string? text)
        {
            _BaseWriter.WriteProcessingInstruction(name, text);
        }

        public override void WriteRaw(string data)
        {
            _BaseWriter.WriteRaw(data);
        }

        public override void WriteRaw(char[] buffer, int index, int count)
        {
            _BaseWriter.WriteRaw(buffer, index, count);
        }

        public override void WriteStartAttribute(string? prefix, string localName, string? ns)
        {
            _BaseWriter.WriteStartAttribute(prefix, localName, ns);
        }

        public override void WriteStartDocument(bool standalone)
        {
            _BaseWriter.WriteStartDocument(standalone);
        }

        public override void WriteStartDocument()
        {
            _BaseWriter.WriteStartDocument();
        }

        public override void WriteStartElement(string? prefix, string localName, string? ns)
        {
            _BaseWriter.WriteStartElement(prefix, localName, ns);
        }

        public override WriteState WriteState
        {
            get { return _BaseWriter.WriteState; }
        }

        public override void WriteString(string? text)
        {
            _BaseWriter.WriteString(text);
        }

        public override void WriteSurrogateCharEntity(char lowChar, char highChar)
        {
            _BaseWriter.WriteSurrogateCharEntity(lowChar, highChar);
        }

        public override void WriteWhitespace(string? ws)
        {
            _BaseWriter.WriteWhitespace(ws);
        }
    }
}
