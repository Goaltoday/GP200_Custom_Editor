# Known limits

- Custom requires the matching negotiated USB capabilities. The capability mask does not prove the complete hash or identity of installed firmware.
- Delay Input is detected per model from active preset data and Scene ownership. The global capability mask alone cannot distinguish the layouts. When a Scene import asks for a model, first select it on the pedal and let the editor read it. Opening a local file never enables new controls on the pedal.
- On Custom firmware before USB Bindings R1, the active block layout can affect Quick and EXP when reading an inactive preset. Select the preset before comparing or exporting assignments on those versions. USB Bindings R1 uses the stored model. Scene capture still selects the preset and checks it again.
- Parametric EQ uses the physical parameter slot for Quick and EXP. The display order differs from the slot order. Review assignments made with earlier editors before saving them again. An old file may point to a valid parameter other than the one you intended.
- Editing installed FX Lab effects requires a matching live catalog with universal selection and admission support. The built-in loader requires a compatible destination catalog and persistent save service. It installs existing packages. Keep your originals, as the pedal exposes metadata only. Refresh the catalog after changes made by another application. A Scene file with a missing or mismatched effect cannot be validated from its family and ordinal alone.
- Physical EXP and clock settings can change live values during import. The editor stages the assigned BASE values and patch tempo before STORE and checks readback. Keep the expression pedal still during import. A failed verification can occur after preset replacement. Inspect the destination and retain the backup before retrying.
- CHAIN+FX has no dedicated MXE1 flag. The editor recognizes a valid loop tag and remembers it for the current live connection. Neither `0x2FFFF` nor BranchPan proves support.
- Scenes Universal exposes A through H and native Drop Tune after device discovery. Eight-Scene recall uses USB MIDI CC 80. Enable USB Only or Mixed input and a valid channel or Omni. Right-click a Scene to capture, then save the preset to retain it. New slots use BASE when expanding a four-Scene bank.
- Keep the original .gpscene file. Eight-Scene imports require compatible firmware and a bank that fits the device. Plain .prst files do not contain a Scene bank.
- Offline Scene files preserve the original Scene bank. Changes to block order, routing topology or algorithms require restoring the original layout or exporting a preset without Scenes.
- Save in the active position uses native STORE, but the host does not fully verify persistent SC10 by reloading A–D after every in-place save.
- Multi-position writes are not atomic; errors do not imply automatic rollback. Retain the reported backup and inspect the actual device before retrying.
- Native NAM loading requires recovery protection and a free/unselected destination. One selected NAM block maximum, including bypassed blocks; 32 stored models.
- Local BIN/manifest NAM inventory was removed. Installed names are read over USB.
- Original manufacturer illustrations, official chain icons and generated WAH images with visible brand marks are omitted. Other effect illustrations are included where project-created artwork exists; text fallbacks remain functional for missing images.

Firmware update and factory reset are outside the application scope. This publication does not include hardware diagnostic commands or claim audio-equivalence certification.
