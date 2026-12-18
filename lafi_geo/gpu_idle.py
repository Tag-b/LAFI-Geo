"""Read-only shared GPU occupancy checks for the training launcher."""
import csv
import io
import re
import subprocess
import xml.etree.ElementTree as ET


def query(arguments):
    return subprocess.check_output(['nvidia-smi', *arguments], text=True, timeout=15, stderr=subprocess.STDOUT)


def device_mapping(gpus, text):
    mapping = {}
    for row in csv.reader(io.StringIO(text)):
        if len(row) != 2:
            raise ValueError('Cannot read GPU index/UUID mapping')
        index, uuid = int(row[0].strip()), row[1].strip()
        if index in mapping or not re.fullmatch(r'GPU-[A-Za-z0-9-]+', uuid):
            raise ValueError('Duplicate GPU index or invalid UUID')
        mapping[index] = uuid
    if set(mapping) != set(gpus) or len(set(mapping.values())) != len(gpus):
        raise ValueError('Missing/duplicate requested physical GPUs')
    return mapping


def number(text, suffix):
    match = re.fullmatch(r'([0-9]+(?:\.[0-9]+)?)\s*'+re.escape(suffix), (text or '').strip())
    if not match:
        raise ValueError('Unavailable/invalid GPU metric: '+str(text))
    return float(match[1])


def parse_snapshot(xml, mapping):
    root = ET.fromstring(xml)
    by_uuid = {}
    for node in root.findall('gpu'):
        uuid = node.findtext('uuid', '').strip()
        if uuid in by_uuid:
            raise ValueError('Duplicate GPU UUID in snapshot')
        by_uuid[uuid] = node
    rows = []
    for index, uuid in sorted(mapping.items()):
        if uuid not in by_uuid:
            raise ValueError('Requested GPU missing from snapshot: '+str(index))
        node = by_uuid[uuid]
        processes = node.find('processes')
        if processes is None or (processes.text or '').strip() not in ('', 'None'):
            raise ValueError('GPU process information is unavailable')
        # XML includes compute and graphics processes, including other users.
        found = list(processes)
        if any(child.tag != 'process_info' for child in found):
            raise ValueError('Unrecognized GPU process record')
        used = number(node.findtext('fb_memory_usage/used'), 'MiB')
        gpu_util = number(node.findtext('utilization/gpu_util'), '%')
        memory_util = number(node.findtext('utilization/memory_util'), '%')
        if gpu_util > 100 or memory_util > 100:
            raise ValueError('GPU utilization outside 0..100')
        rows.append({'gpu': index, 'uuid': uuid, 'used_mib': used, 'gpu_util_percent': gpu_util,
                     'memory_util_percent': memory_util,
                     'processes': [{'pid': child.findtext('pid', 'unknown'),
                                    'type': child.findtext('type', 'unknown')}
                                   for child in found]})
    return rows


def idle(rows, max_memory_mib):
    return bool(rows) and all(row['used_mib'] <= max_memory_mib and row['gpu_util_percent'] == 0
                             and row['memory_util_percent'] == 0 and not row['processes'] for row in rows)
