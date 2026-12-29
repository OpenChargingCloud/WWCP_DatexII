# Working on WWCP_DatexII

WWCP_DatexII reads and writes the DATEX II 3.7 publications of charging
infrastructure the EU regulation AFIR asks for, as XML and as JSON, maps them to
and from POI3, and pushes them to the German national access point (Mobilithek).
Use English for code, comments, documentation and commit messages, and German
with the maintainer.

## Find the right file

| Area | Where |
| --- | --- |
| The data model, by DATEX II namespace | `WWCP_DatexII/DataStructures/` |
| JSON in its two dialects | `DatexIIJSON` in `WWCP_DatexII/DataStructures/` |
| The XML schemas, embedded into the library | `WWCP_DatexII/Schemas/3.7/` |
| The mapping to and from POI3, and what it leaves out | `WWCP_DatexII_Adapter/POI3/`, with a README |
| Publications served for a pull | `WWCP_DatexII_WebAPI/DatexIIHTTPAPI.cs` |
| Publications pushed to the Mobilithek | `WWCP_DatexII_WebAPI/MobilithekPushClient.cs` |
| Tests, the official JSON schemas and the Mobilithek's schemas and examples | `WWCP_DatexII_Tests/` |
| How the classes belong together | [DataModel.md](DataModel.md) |
| What DATEX II cannot tell yet | [ProposedExtensions](ProposedExtensions/README.md) |

## Rules to keep

- **The schemas decide**, not what this library does today. The classes are
  written by hand after them; nothing is generated.
- **Misspelled names are the standard's.** `permananentlyClosed`, `onstreet`,
  `cryoCompressedHydrogren`, `roamingPlatfom` and others are written as the
  schemas spell them. The [README](README.md#known-datexii-specification-issues)
  lists them. Do not correct them.
- **The two JSON dialects differ on purpose.** `DATEXII_3_7` follows the official
  JSON schemas, `Mobilithek_01_00_00` the older profile the Mobilithek validates
  against. A change for one must not leak into the other: test both.
- **Do not edit the schemas and examples** in `Schemas/` and
  `WWCP_DatexII_Tests/Documentation/`. They are copies of what others publish. A
  new release goes beside the old one, as
  [the README describes](README.md#taking-over-changes-of-the-data-model), which
  also records what was compared last.
- An enumeration value the schemas do not know is written as `_extended` with its
  `_extendedValue`, and read back as itself.
- What POI3 can tell and DATEX II cannot, or the other way round, belongs into the
  README of the adapter. Do not drop it silently.
- The Mobilithek's certificate is checked, for revocation too. Do not weaken that
  to make a push succeed.
- Parse and format numbers and times with `CultureInfo.InvariantCulture`.

## Build and test

There is no solution file and no CI here. You need the .NET 11 SDK and, beside
this repository, at the least `Hermod`, `Styx`, `WWCP_Core`, `WWCP_POI`,
`TOTP.NET`, `COSE.NET`, `MetrologicalCBOR.NET` and `DCC.NET`. The projects refer
to them by relative path. The easiest place to work is a superproject that has
them in its `libs/`.

```sh
dotnet test WWCP_DatexII_Tests/WWCP_DatexII_Tests.csproj --configuration Release
```

- The tests validate what the library writes against the XML schemas and both
  sets of JSON schemas. A new field needs a test that writes it.
- No test talks to the Mobilithek or anybody else: servers and revocation lists
  are on `127.0.0.1`, on ports taken from the operating system.
- The tests refer to `WWCP_POI3_Tests`. Keep the versions of the test packages in
  step with it.

## Style

Follow the file you are in: block-scoped namespaces, `#region` per member,
framework type names (`String`, `Boolean`, `UInt32`), aligned declarations and
XML documentation on public members. New files start with the AGPL header of the
existing ones. A comment says why, not what.

## Prepare the change

- Add a test that fails without the change.
- Update [DataModel.md](DataModel.md) when classes change, and the README of the
  adapter when the mapping does.
- Commit and push only when the maintainer asks for it. Sign commits, and stage
  files by path, never `git add -A`.
- Push to all three remotes and check each one: `origin` (GitHub), `git1` and
  `git2`.
- State which checks you ran and which you left out.
