# 0.1.29 Release Notes

- Fixed UGUI intercepting Enter and the arrow keys when no control has focus and no initial selection is set. Enter now confirms vanilla dialogs, and the arrow keys pan the map.
- Fixed UGUI controls intercepting Space and preventing the game from pausing. Enter still submits, and text fields still accept spaces.
- Improved batching for trails, lines and selected vanilla effects to reduce draw calls and reuse geometry buffers.
- Map HDR now defaults to Experiment when unset or reset. Existing selections are preserved. Fixed depth and stencil writes for some effects in this mode.
- Unity export tools are now under the top-level RimUnity menu. The prefab export window shows the underlying causes of export and cleanup failures separately.
