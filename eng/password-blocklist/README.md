# Rebuild the offline password policy data

Use .NET 10 and the exact gchan/password_blocklist input named in
[the data notice](../../src/Doka.Scim/Credentials/Data/NOTICE.txt).
The generator verifies the original bytes before processing. It uses
the production Unicode 18 OpaqueString and D145 implementations and
applies no assignment-length filter to the corpus.

```sh
dotnet run --file eng/password-blocklist/generate.cs -- /path/to/Top1pt6Million-probable-v2.txt /tmp/Blocklist.b64
```

For the pinned source the decoded image contains 1,636,548 keys and
20,571,118 bytes. Its SHA-256 is listed in the data notice and
checked by the runtime loader. The 1,667,462 source rows include
29,893 candidates of 15 to 1,024 NFC scalars contributing 29,890
distinct D145 keys. The longest source candidate has 30 NFC scalars.
The policy also checks authorized context values at assignment time.

The runtime uses the embedded image without network or filesystem
access. Input recovery, corpus generation and integrity verification
are separate from request handling.
