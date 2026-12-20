use std::fs;
use std::io::{self, BufReader};
use std::path::Path;
use std::thread;
use std::time::{Duration, Instant};

use belf_module_protocol::{FrameReader, MessageKind, ProtocolEnvelope, write_frame};
use serde_json::json;

const FRAME_LIMIT: usize = 1024 * 1024;

fn main() {
    let module_id = fs::read_to_string("fixture-module-id")
        .expect("fixture module ID")
        .trim()
        .to_owned();
    let mode = fs::read_to_string("fixture-mode")
        .unwrap_or_else(|_| "normal".to_owned())
        .trim()
        .to_owned();
    fs::write("fixture-started", b"ready\n").expect("fixture startup marker");
    if mode == "hang-startup" {
        thread::sleep(Duration::from_secs(5));
        return;
    }
    if mode == "gate-startup" {
        let deadline = Instant::now() + Duration::from_secs(30);
        while !Path::new("fixture-startup-release").is_file() && Instant::now() < deadline {
            thread::sleep(Duration::from_millis(5));
        }
        return;
    }
    send(&ProtocolEnvelope {
        protocol_version: 1,
        message_id: format!("{module_id}_ready"),
        module_id: module_id.clone(),
        organization_id: None,
        device_id: None,
        kind: MessageKind::Health,
        name: "ready".to_owned(),
        timestamp: "2026-12-20T12:00:00Z".to_owned(),
        idempotency_key: None,
        payload: json!({ "status": "ready" }),
    });

    let stdin = io::stdin();
    let mut reader = FrameReader::new(BufReader::new(stdin.lock()), FRAME_LIMIT);
    while let Some(command) = reader.read_frame().expect("command frame") {
        match mode.as_str() {
            "crash" => std::process::exit(17),
            "timeout" => {
                thread::sleep(Duration::from_secs(5));
                continue;
            }
            "event" => send(&ProtocolEnvelope {
                protocol_version: 1,
                message_id: format!("{}_event", command.message_id),
                module_id: module_id.clone(),
                organization_id: command.organization_id.clone(),
                device_id: command.device_id.clone(),
                kind: MessageKind::Event,
                name: format!("{module_id}.observation-available"),
                timestamp: "2026-12-20T12:00:01Z".to_owned(),
                idempotency_key: Some(format!("{}_event", command.message_id)),
                payload: json!({ "observationId": "observation_123" }),
            }),
            _ => {}
        }
        send(&ProtocolEnvelope {
            protocol_version: 1,
            message_id: command.message_id,
            module_id: module_id.clone(),
            organization_id: command.organization_id,
            device_id: command.device_id,
            kind: MessageKind::Result,
            name: command.name,
            timestamp: "2026-12-20T12:00:02Z".to_owned(),
            idempotency_key: None,
            payload: json!({ "accepted": true }),
        });
    }
}

fn send(envelope: &ProtocolEnvelope) {
    let stdout = io::stdout();
    write_frame(&mut stdout.lock(), envelope, FRAME_LIMIT).expect("fixture response");
}
