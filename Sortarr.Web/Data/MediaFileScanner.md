# Test cases


- file on disk matches file in DB ( name and size ) 
- file on disk not in current Album in DB
    - not in another album -> **NEW file**
    - in another album -> **DUPLICATE file**
- file on disk in current Album in DB but size differs -> **MODIFIED file**
