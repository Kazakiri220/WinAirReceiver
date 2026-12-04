# Legal Notes

This is an engineering note, not legal advice.

## License

WinAirReceiver is GPL-3.0-or-later. The intent is to prevent closed-source integration or redistribution of derivative versions while allowing open-source collaboration.

## Compatibility

Prefer dependencies under MIT, BSD, ISC, Apache-2.0, MPL-2.0, or other GPLv3-compatible terms. Avoid dependencies with unclear provenance or incompatible redistribution terms.

## Apple and AirPlay

WinAirReceiver is not affiliated with, endorsed by, or certified by Apple. AirPlay, iPhone, iPad, and related marks belong to Apple.

The project scope is local-network audio reception. It does not support DRM playback, video, screen mirroring, or circumvention of protected content.

## RAOP Key Handling

Traditional AirPlay 1 / RAOP compatibility may involve key material used by older open-source receiver implementations. This must be treated as an explicit risk area.

> [MAINTAINER TODO] Add RAOP compatibility key provenance/legal wording here before publishing a release that relies on the bundled key.

Implementation rule:

- Keep key handling behind an interface.
- Do not copy key handling implementation code from legacy receivers.
- Keep the bundled compatibility key as committed product code, not a loose release-package file.
- Keep the external key-file override for users who configure one explicitly.
- Never log private key material, decrypted session keys, full Authorization headers, or passwords.
